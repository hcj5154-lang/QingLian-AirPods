using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

[assembly: AssemblyTitle("轻连 · AirPods Pro 3")]
[assembly: AssemblyProduct("轻连")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyDescription("AirPods Pro 3 蓝牙配对与重连助手")]

namespace EarLink {
    internal sealed partial class Shell {
        readonly Window window;
        readonly Grid page;
        Forms.NotifyIcon tray;
        readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        int version, ticks;
        string screen = "", radio = "unknown";
        bool radioBusy, closed;
        const string Blue = "#225FE6", Ink = "#15233F", Grey = "#526681", Green = "#087B58";
        const string SearchIcon = "\uE721", Headphones = "\uE7F6", Arrow = "\uE76C",
            HelpIcon = "\uE897", Bluetooth = "\uE702", Retry = "\uE72C", Speaker = "\uE767";
        string favorite = "";
        readonly string prefPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                                 "QingLianAirPods", "device.txt");
        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hWnd, int attr, ref int value, int size);

        static object Load(string name) {
            using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
                return XamlReader.Load(s);
        }
        T Find<T>(string name) where T : FrameworkElement { return (T)window.FindName(name); }
        public Shell() {
            window = (Window)Load("Shell.xaml");
            double ratio = Math.Min(1,Math.Min((SystemParameters.WorkArea.Height-12)/610, (SystemParameters.WorkArea.Width-12)/428));
            if (ratio<1 && ratio>0) { window.Width=428*ratio; window.Height=610*ratio; }
            page = Find<Grid>("Page");
            var mark=(Viewbox)Load("Logo.xaml");
            Find<Image>("Mark").Source = new DrawingImage(new GeometryDrawing(
                new VisualBrush(mark) { AutoLayoutContent=true },null,new RectangleGeometry(new Rect(0,0,64,64))));
            Find<Grid>("Bar").MouseLeftButtonDown += (s,e) => {
                if (e.LeftButton == MouseButtonState.Pressed) try { window.DragMove(); } catch (InvalidOperationException) {}
            };
            Find<Button>("Exit").Click += (s,e) => window.Close();
            Find<Button>("Tray").Click += (s,e) => Hide();
            Find<Button>("Radio").Click += (s,e) => Settings(false);
            window.SourceInitialized += (s,e) => {
                try {
                    int corner = 2;
                    DwmSetWindowAttribute(new WindowInteropHelper(window).Handle,33,ref corner,4);
                } catch { }
            };
            window.StateChanged += (s,e) => { if(window.WindowState==WindowState.Minimized && tray!=null) window.Hide(); };
            window.Closed += (s,e) => {
                closed=true; version++; StopSearch(); timer.Stop();
                if(tray!=null) {tray.Visible=false; tray.Dispose();}
            };
            window.PreviewKeyDown += (s,e) => {
                if(e.Key!=Key.Escape || screen=="busy") return;
                e.Handled=true;
                if(screen=="home") Hide(); else Home();
            };
            window.Activated += (s,e) => {
                if(window.IsLoaded) {
                    CheckRadio();
                    if(screen=="saved") RefreshSaved();
                    else if(screen=="home") CheckSavedAirPods();
                }
            };
            try {
                Guid key;
                if(File.Exists(prefPath) && Guid.TryParse(File.ReadAllText(prefPath), out key)) favorite=key.ToString("D");
            } catch { }
            timer.Tick += (s,e) => {
                ++ticks;
                if(!window.IsVisible) return;
                if(ticks%8==0 && screen!="busy") CheckRadio();
                if(screen=="saved" && ticks%3==0) RefreshSaved();
                if(screen=="home" && ticks%5==0) CheckSavedAirPods();
                UpdateTime();
            };
            Home();
        }
        void SaveDevice(Headset h) {
            favorite=h.Key;
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(prefPath));
                File.WriteAllText(prefPath,h.Key);
            } catch { }
        }
        public void Present() {
            if(closed) return;
            window.Show(); window.WindowState=WindowState.Normal; window.Activate();
        }
        void Hide() {
            if(screen=="scan" && searching) Home();
            if(tray!=null) window.Hide(); else window.WindowState=WindowState.Minimized;
        }
        void RunDesktop() {
            try {
                var icon = System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location);
                var menu = new Forms.ContextMenuStrip();
                menu.Items.Add("打开轻连",null,(s,e)=>Present());
                menu.Items.Add("连接常用耳机",null,(s,e)=>QuickConnect());
                menu.Items.Add("Windows 蓝牙设置",null,(s,e)=>Settings(false));
                menu.Items.Add(new Forms.ToolStripSeparator());
                menu.Items.Add("退出",null,(s,e)=>window.Close());
                tray = new Forms.NotifyIcon { Icon=icon, Text="轻连 · AirPods Pro 3", ContextMenuStrip=menu,Visible=true };
                tray.MouseClick += (s,e)=> { if(e.Button==Forms.MouseButtons.Left) Present(); };
            } catch { if (tray!=null) tray.Dispose(); tray=null; }
            window.Loaded += (s,e) => {
                timer.Start();
                if(Environment.GetCommandLineArgs().Skip(1).Contains("--scan")) Search(false);
                else { CheckRadio(); CheckSavedAirPods(); }
            };
            Application.Current.Run(window);
        }
        void Settings(bool sound) {
            try { Process.Start(new ProcessStartInfo(sound ? "ms-settings:sound" : "ms-settings:bluetooth") { UseShellExecute=true }); }
            catch { MessageBox.Show(window, sound ? "请按 Win + I，打开“系统 → 声音”。" : "请按 Win + I，打开“蓝牙和设备”。","轻连"); }
        }
        async void CheckRadio() {
            if(radioBusy) return;
            radioBusy=true;
            try { SetRadio(await Pairing.RadioAsync()); }
            catch { SetRadio("unknown"); }
            finally { radioBusy=false; }
        }
        void SetRadio(string value) {
            if(closed) return;
            radio = value;
            Find<TextBlock>("RadioText").Text = radio=="on"?"蓝牙已开启":radio=="off"?"蓝牙已关闭":radio=="absent"?"未检测到蓝牙":"蓝牙设置";
            Find<System.Windows.Shapes.Ellipse>("RadioDot").Fill = ColorOf(radio=="on"?"#18A278":radio=="unknown"?"#8191AA":"#E38E21");
        }
        static Brush ColorOf(string code) {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(code)); b.Freeze(); return b;
        }
        static string Clean(string text) {
            return Regex.Replace(text??"", @"[\p{Cc}\p{Cf}\p{Zl}\p{Zp}]", " ").Trim();
        }
        static TextBlock Label(string t,double size, string color, bool bold=false, bool center=false) {
            return new TextBlock { Text=t, FontSize=size, Foreground=ColorOf(color),
                FontWeight=bold ? FontWeights.SemiBold:FontWeights.Normal,
                TextAlignment=center ? TextAlignment.Center : TextAlignment.Left,
                TextWrapping=TextWrapping.Wrap, VerticalAlignment=VerticalAlignment.Center };
        }
        static TextBlock Icon(string glyph,double size, string color) {
            var t = Label(glyph,size,color,false,true);
            t.FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
            t.TextWrapping=TextWrapping.NoWrap;
            return t;
        }
        static Button MakeButton(string title, Action action, string style="plain",string glyph=null) {
            var b=new Button();
            AutomationProperties.SetName(b,title);
            string clr = style=="main" ? "#FFFFFF" : style=="nav" ? Ink : "#1D56C0";
            b.Foreground=ColorOf(clr);
            b.Background=ColorOf(style=="main"?Blue:style=="sub"?"#E5EDFE":style=="white"?"#FFFFFF":"#00000000");
            b.FontSize = style=="main"?16:14;
            if(glyph!=null) {
                var stack=new StackPanel {Orientation=Orientation.Horizontal};
                var i=Icon(glyph, style=="main"?18:16,clr);
                i.Margin=new Thickness(0,1,9,0);
                stack.Children.Add(i); stack.Children.Add(Label(title,b.FontSize,clr,true));
                b.Content=stack;
            } else b.Content=title;
            b.Click += (s,e) => action();
            return b;
        }
        static Border Card(UIElement child, string bg="#FFFFFF",double radius=16) {
            return new Border {Background=ColorOf(bg), CornerRadius=new CornerRadius(radius), Child=child};
        }
        T Put<T>(T element, double top, double height, double left=0, double width=376) where T : FrameworkElement {
            element.Width=width; element.Height=height; element.Margin=new Thickness(left,top,0,0);
            element.HorizontalAlignment=HorizontalAlignment.Left;
            element.VerticalAlignment=VerticalAlignment.Top;
            page.Children.Add(element);
            return element;
        }
        TextBlock Text(string title,double top,double size=14,string color=Grey,bool bold=false,bool center=false,double height=26) {
            var label=Label(title,size,color,bold,center);
            Put(new Grid {Children={label}},top,height);
            return label;
        }
        TextBlock Paragraph(string message,double top,double height=52,bool center=false) {
            var t=Text(message,top,14,Grey,false,center,height);
            t.LineHeight=23;
            t.LineStackingStrategy=LineStackingStrategy.BlockLineHeight;
            return t;
        }
        Button ActionButton(string title,Action fn,double top,string style="main",string glyph=null,double height=50) {
            return Put(MakeButton(title,fn,style,glyph),top,height);
        }
        void Row(string title, string glyph, double top, Action action) {
            var b=MakeButton(title,action,"white");
            b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            b.Padding=new Thickness(16,0,16,0);
            var g=new Grid();
            var i=Icon(glyph,18,Blue); i.HorizontalAlignment=HorizontalAlignment.Left;
            var t=Label(title,14,Ink,true); t.Margin=new Thickness(33,0,32,0);
            var a=Icon(Arrow,13,Grey); a.HorizontalAlignment=HorizontalAlignment.Right;
            g.Children.Add(i); g.Children.Add(t); g.Children.Add(a);
            b.Content=g; Put(b,top,50);
        }
        int Reset(string view,bool back=true) {
            version++; StopSearch(); page.Children.Clear(); screen=view;
            if(back) {
                var b=MakeButton("返回",Home,"nav","\uE72B"); b.HorizontalContentAlignment=HorizontalAlignment.Left;
                b.Padding=new Thickness(1,0,0,0); Put(b,0,38,0,80);
            }
            return version;
        }
        void Art(bool tap,int top,int height) {
            var picture=(Viewbox)Load("Case.xaml");
            var hint=(Canvas)picture.FindName("Tap");
            hint.Visibility=tap?Visibility.Visible:Visibility.Collapsed;
            Put(picture,top,height);
        }
        void Home() {
            Reset("home",false);
            Art(true,6,215);
            Text("轻点两下充电盒正面",230,25,Ink,true,true,39);
            Paragraph("两只耳机放回盒内，打开盒盖并靠近电脑。\n看到白灯闪烁后，保持开盖并开始搜索。",278,52,true);
            ActionButton("搜索附近的耳机",()=>Search(false),352,"main",SearchIcon,52);
            Row("搜不到耳机？",HelpIcon,424,Help);
            Row("已配对的耳机",Headphones,482,()=>Saved(""));
        }
        void Hint(int index,string title,string description,int y) {
            var n=Card(Label(index.ToString(),14,Blue,true,true),"#DCE9FF",14);
            Put(n,y,28,0,28);
            Put(new Grid{Children={Label(title,16,Ink,true)}},y-1,27,40,334);
            var t=Label(description,14,Grey);
            t.LineHeight=22; t.LineStackingStrategy=LineStackingStrategy.BlockLineHeight;
            Put(new Grid{Children={t}},y+29,48,40,334);
        }
        void Help() {
            Reset("help");
            Text("搜不到 AirPods Pro 3？",49,24,Ink,true,false,38);
            Hint(1,"确认白灯在闪烁","两只耳机放回盒内，开盖后轻点两下盒子正面。白灯没闪时，先检查耳机和充电盒的电量。",111);
            Hint(2,"让耳机靠近电脑","先断开手机上的耳机连接。台式机还可以检查机箱背面的无线天线是否接好。",211);
            Hint(3,"扩大 Windows 的搜索范围","在系统“添加设备”里选“蓝牙”，如有“显示所有设备”就点开，或将“蓝牙设备发现”调为“高级”。",311);
            ActionButton("换用兼容搜索",()=>Search(true),427,"main",SearchIcon);
            ActionButton("打开 Windows 蓝牙设置",()=>Settings(false),488,"plain",Bluetooth,40);
        }
        void Notice(string title,string info,string action,Action fn,bool sound=false) {
            Reset("notice");
            Art(false,48,168);
            Text(title,235,23,Ink,true,true,43);
            Paragraph(info,289,82,true);
            ActionButton(action,fn,409);
            ActionButton(sound?"打开声音设置":"打开 Windows 蓝牙设置",()=>Settings(sound),474,"sub",sound?Speaker:Bluetooth,49);
        }
        void Busy(string title,string desc,string message) {
            Reset("busy",false); Art(false,18,186);
            Text(title,227,24,Ink,true,true,38);
            var t=Text(Clean(desc),281,17,Blue,true,true,31); t.TextWrapping=TextWrapping.NoWrap; t.TextTrimming=TextTrimming.CharacterEllipsis;
            Paragraph(message,328,75,true);
            Put(new ProgressBar{IsIndeterminate=true,Foreground=ColorOf(Blue),Background=ColorOf("#DBE8FF"),BorderThickness=new Thickness(0)},435,4,58,260);
        }
        [STAThread] public static void Main() {
            bool first;
            using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\QingLian.AirPods3.Open.0DE481BC",out first)) {
                if(!first){ signal.Set(); return; }
                try {
                    var app=new Application();
                    var shell=new Shell();
                    var registration = ThreadPool.RegisterWaitForSingleObject(signal, (s,to) => {
                        if(!app.Dispatcher.HasShutdownStarted) app.Dispatcher.BeginInvoke(new Action(shell.Present));
                    }, null,Timeout.Infinite,false);
                    try { shell.RunDesktop(); } finally { registration.Unregister(null); }
                } catch(Exception e) {
                    MessageBox.Show("轻连未能启动。请尝试在 Windows 蓝牙设置中添加设备。\n"+e.GetBaseException().Message,"轻连");
                }
            }
        }
    }
}

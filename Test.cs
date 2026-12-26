using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Threading;
using System.Threading.Tasks;
using System.IO;
using System.Diagnostics;
using System.Linq;

namespace EarLink {
    class ShellTest {
        [STAThread] public static int Main(string[] args) {
            try {
                var app=new Application{ ShutdownMode=ShutdownMode.OnExplicitShutdown };
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
                app.Startup += async (s,e) => {
                    try { await new Shell().Test(args.Contains("scan")); app.Shutdown(0); }
                    catch(Exception ex) { Console.WriteLine(ex); app.Shutdown(1); }
                };
                return app.Run();
            } catch(Exception e) {Console.WriteLine(e);return 1;}
        }
    }
    internal sealed partial class Shell {
        void Shot(string path) {
            var r=Find<System.Windows.Controls.Grid>("Root");
            r.Measure(new Size(428,610)); r.Arrange(new Rect(0,0,428,610)); r.UpdateLayout();
            var b=new RenderTargetBitmap(428*2,610*2,192,192,PixelFormats.Pbgra32);
            b.Render(r); var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(b));
            using (var st=File.Create(path+".png"))enc.Save(st);
        }
        public async Task Test(bool scan) {
            using(var ic=System.Drawing.Icon.ExtractAssociatedIcon(typeof(Shell).Assembly.Location)) Console.WriteLine("Icon="+ic.Size);
            SetRadio(await Pairing.RadioAsync()); Console.WriteLine("Radio="+radio);
            Shot("start"); Help();Shot("help"); ScanView(false); Shot("scan");
            var mock="Bluetooth#Bluetooth18:c4:00:00:03:00-12:34:56:78:90:ab";
            if(ReadAddress(mock)!="1234567890AB")throw new Exception("address");
            Candidate(mock,"我的 AirPods Pro 3",null);
            Candidate(mock+"23","长名称很长很长测试 Windows Demo Bluetooth headphones XYZ",null);
            EndSearch("");Shot("found");
            ScanView(false); EndSearch(""); Shot("empty");
            ScanView(true); EndSearch(""); Shot("empty2");
            Saved(""); await Task.Delay(250);
            Console.WriteLine("Real paired audio count="+results.Children.Count);
            var pods=new Headset{Name="我的 AirPods Pro 3",Address="1234567890AB",Key="a",Active=true};
            var other=new Headset{Name="蓝牙耳机",Address="1234567890AC",Key="b"};
            var list=new List<Headset>{other,pods};
            if(Target(list)!=pods || Match(list,"1234567890AC",pods.Name)!=other)throw new Exception("selection");
            DrawSaved(list);Shot("paired");
            Busy("正在配对",pods.Name,"请保持开盖，并在 Windows 弹窗中确认设备。\n配对时请不要关闭轻连。");Shot("progress");
            Notice("未完成配对","未收到耳机回应，请重新进入配对模式。","重新搜索",()=>{});Shot("notice");
            Home();
            Console.WriteLine("Render OK");
            if(!scan)return;
            foreach(bool compat in new bool[]{false,true}){
                var sw=Stopwatch.StartNew();
                Search(compat);
                await Task.Delay(500);
                while((screen=="home" || searching) && sw.Elapsed.TotalSeconds<48) await Task.Delay(200);
                if(screen!="scan" || searching)throw new Exception("Unexpected state "+screen+" "+searching);
                Console.WriteLine("mode="+compat+" seconds="+sw.Elapsed.TotalSeconds+" completed="+scanTitle.Text+" count="+results.Children.Count);
                if(scanTitle.Text.Contains("未完成"))Console.WriteLine("error="+scanSub.Text);
                if(results.Children.Cast<System.Windows.Controls.Border>().Any(x=>x.Child!=null))Console.WriteLine("UI populated");
                Home();
            }
        }
    }
}

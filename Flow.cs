using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace EarLink {
    internal sealed partial class Shell {
        Pairing watcher;
        bool searching, classicMode, classicRunning;
        StackPanel results;
        TextBlock scanTitle, scanSub, empty, total;
        ProgressBar progress;
        Button change, again;
        readonly Stopwatch elapsed=new Stopwatch();
        static string ReadAddress(string id) {
            var m=Regex.Matches(id??"", @"(?i)(?<![a-f0-9])(?:[0-9a-f]{2}[:-]){5}[0-9a-f]{2}(?![a-f0-9])");
            if(m.Count==0) return "";
            return m[m.Count-1].Value.ToUpperInvariant().Replace(":","").Replace("-","");
        }
        static string Suffix(string address) {
            return !String.IsNullOrWhiteSpace(address) && address.Length>=4 ? "  ·  尾号 "+address.Substring(address.Length-4) : "";
        }
        void StopSearch() {
            searching=false; elapsed.Stop(); var old=watcher; watcher=null;
            if(old!=null) old.Dispose();
        }
        void UpdateTime() {
            if(screen!="scan" || !searching) return;
            int max=classicMode?11:30;
            int sec=(int)elapsed.Elapsed.TotalSeconds;
            total.Text=sec<max?(max-sec)+" 秒":"正在完成";
            progress.Value=Math.Min(99,100.0*sec/max);
        }
        void ListArea(int top,int height) {
            results=new StackPanel();
            Put(new ScrollViewer {Content=results, VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled, CanContentScroll=false},top,height);
            empty=Text("",top+height/2-41,14,Grey,false,true,82); empty.IsHitTestVisible=false;
        }
        static Border DeviceRow(string name,string subtitle,string title,bool good,Action fn,bool headset) {
            var holder=new Grid {Height=74, Margin=new Thickness(14,0,12,0)};
            holder.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(44)});
            holder.ColumnDefinitions.Add(new ColumnDefinition());
            holder.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(72)});
            var icon=Card(Icon(headset?Headphones:Bluetooth,19,good?Green:Blue),good?"#DDF7EF":"#E8F0FF",12);
            icon.Width=36;icon.Height=36;icon.HorizontalAlignment=HorizontalAlignment.Left;
            holder.Children.Add(icon);
            var captions=new StackPanel {VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(2,0,6,0)};
            var n=Label(Clean(name),15,Ink,true);
            n.TextWrapping=TextWrapping.NoWrap; n.TextTrimming=TextTrimming.CharacterEllipsis; n.ToolTip=Clean(name);
            captions.Children.Add(n);
            var small=Label(subtitle,12,good?Green:Grey);
            small.TextWrapping=TextWrapping.NoWrap; small.TextTrimming=TextTrimming.CharacterEllipsis;
            small.Margin=new Thickness(0,4,0,0); captions.Children.Add(small);
            Grid.SetColumn(captions,1);holder.Children.Add(captions);
            var b=MakeButton(title,fn,good?"sub":"main"); b.Height=36; b.FontSize=14; b.Padding=new Thickness(3,0,3,0);
            AutomationProperties.SetName(b,title+" "+Clean(name)+" "+subtitle);
            Grid.SetColumn(b,2);holder.Children.Add(b);
            var row=Card(holder);row.Margin=new Thickness(0,0,0,8);
            return row;
        }
        static bool AppleName(string name) {return Regex.IsMatch(name??"", "air\\s*pods",RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);}
        void Candidate(string id,string name,FoundDevice old) {
            string addr=old==null?ReadAddress(id):old.Address;
            name=Clean(name);
            if(name.Length==0) return;
            bool apple=AppleName(name);
            var row=DeviceRow(name,"未配对"+Suffix(addr),"配对",false,()=>Pair(id,name,addr,old),apple);
            if(apple) results.Children.Insert(0,row); else results.Children.Add(row);
            empty.Visibility=Visibility.Collapsed;
            scanSub.Text="只选择你自己的耳机。如果改过名字，请认准新名称和设备尾号。";
        }
        void ScanView(bool alternate) {
            Reset("scan"); classicMode=alternate; searching=true;
            scanTitle=Text(alternate?"正在兼容搜索":"正在搜索附近设备",49,23,Ink,true,false,38);
            total=Label("",14,Blue,true); total.TextAlignment=TextAlignment.Right;
            Put(new Grid{Children={total}},51,36,294,82);
            progress=Put(new ProgressBar{Maximum=100,Value=0,Background=ColorOf("#DCE7FA"),Foreground=ColorOf(Blue),BorderThickness=new Thickness(0)},99,4);
            scanSub=Paragraph(alternate?"请保持开盖，白灯闪烁时将充电盒靠近电脑。搜索完成后会列出发现的设备。":"保持开盖，让白灯持续闪烁。耳机改过名字也能在这里找到。",116);
            ListArea(181,228);
            empty.Text=alternate?"正在查询经典蓝牙设备…":"等待耳机出现…";
            change=ActionButton(alternate?"改用常规搜索":"换用兼容搜索",()=>Search(!alternate),421,"sub",SearchIcon,48);
            change.IsEnabled=!alternate;
            again=Put(MakeButton("停止搜索",()=>{ if(searching) EndSearch(""); else Search(alternate); }),480,47,0,175);
            again.IsEnabled=!alternate;
            Put(MakeButton("搜不到耳机？",Help),480,47,201,175);
            elapsed.Restart(); UpdateTime();
        }
        void EndSearch(string why) {
            if(!searching || screen!="scan")return;
            StopSearch(); int count=results.Children.Count;
            scanTitle.Text=count>0?"选择你的耳机":String.IsNullOrEmpty(why)?"暂未找到设备":"搜索未完成";
            total.Text=count+" 台"; progress.Value=100;
            change.IsEnabled=true; again.IsEnabled=true; again.Content="重新搜索"; AutomationProperties.SetName(again,"重新搜索");
            if(count==0) {
                scanSub.Text=String.IsNullOrEmpty(why)?"开盖后再次轻点两下充电盒正面，等白灯闪烁再试。":why;
                empty.Text=classicMode?"检查电脑背面的无线天线是否接好。\n也可以在 Windows 蓝牙设置里添加耳机。":"兼容搜索会再做一次经典蓝牙搜索，\n也会列出其他类型的设备。";
                if(classicMode) {
                    page.Children.Remove(change);
                    change=ActionButton("打开 Windows 蓝牙设置",()=>Settings(false),421,"main",Bluetooth,48);
                } else {change.Background=ColorOf(Blue); change.Foreground=Brushes.White; change.Content="换用兼容搜索";}
            }
        }
        async void Search(bool alternate) {
            if(screen=="busy")return;
            if(classicRunning) {
                Notice("上一轮搜索尚未结束","兼容搜索需要约 10 秒，请稍后重试。","再试一次",()=>Search(alternate)); return;
            }
            int check=version;
            string state=await Pairing.RadioAsync();
            if(check!=version)return;
            SetRadio(state);
            if(radio=="off" || radio=="absent") {
                Notice(radio=="off"?"请先开启蓝牙":"未检测到蓝牙适配器",
                    radio=="off"?"点击下方的蓝牙设置打开蓝牙，再回到这里搜索。":"请在 Windows 中检查蓝牙开关和适配器状态，再回来重试。","重新检测并搜索",()=>Search(alternate));
                return;
            }
            ScanView(alternate);
            int run=version;
            try {
                if(alternate) {
                    classicRunning=true;
                    List<FoundDevice> items;
                    try {items=await Task.Run(()=>Classic.Search());} finally {classicRunning=false;}
                    if(run!=version || !searching)return;
                    foreach(var item in items)Candidate("",item.Name,item);
                    EndSearch("");
                } else {
                    var p=new Pairing(); watcher=p;
                    p.Found+=(id,name)=>{ if(watcher==p && run==version)Candidate(id,name,null); };
                    p.Ended+=reason=>{ if(watcher==p && run==version)EndSearch(reason); };
                    p.Start();
                }
            } catch (InvalidOperationException ex) { if(run==version)EndSearch(ex.Message); }
              catch { if(run==version)EndSearch("无法开始搜索，请检查系统蓝牙设置。"); }
        }
        async void Pair(string id,string name,string addr,FoundDevice old) {
            if(screen!="scan")return;
            Busy("正在配对", name, "请保持开盖，并在 Windows 弹窗中确认设备。\n配对时请不要关闭轻连。");
            int run=version;
            try {
                var hwnd=new WindowInteropHelper(window).Handle;
                string err=old==null?await Pairing.PairAsync(id):await Task.Run(()=>Classic.Pair(hwnd,old));
                if(run!=version)return;
                if(err.Length>0){ Notice("未完成配对",err,"重新搜索",()=>Search(old==null)); return; }
                Busy("已配对，正在准备音频",name,"请取出并戴上耳机。Windows 首次配置音频可能需要一点时间。");
                run=version;
                for(int i=0;i<20;i++){
                    if(run!=version)return;
                    var list=await ReadList();
                    if(run!=version)return;
                    var chosen=Match(list,addr,name);
                    if(chosen!=null) {
                        SaveDevice(chosen);
                        if(chosen.Active){ Saved("配对成功，耳机已连接。"); return; }
                        if(i>=7){ Saved("已配对，请戴上耳机并点击“连接”。");return; }
                    }
                    await Task.Delay(950);
                }
                if(run==version) Notice("配对完成","Windows 已完成蓝牙配对，暂时还没有可用的耳机音频。请稍后刷新设备列表。","查看已配对的耳机",()=>Saved(""));
            } catch { if(run==version)Notice("请确认配对状态","没有收到完整的配对结果，请先查看已配对设备。","查看已配对的耳机",()=>Saved("")); }
        }
        static Headset Match(List<Headset> list,string addr,string name) {
            if(list==null)return null;
            if(!String.IsNullOrEmpty(addr))return list.FirstOrDefault(x=>x.Address==addr);
            var exact=list.Where(x=>String.Equals(x.Name,name,StringComparison.OrdinalIgnoreCase)).ToList();
            return exact.Count==1?exact[0]:null;
        }
        static async Task<List<Headset>> ReadList() {
            try { return await Task.Run(()=>BtAudio.List()); }
            catch { return null; }
        }
        Headset Target(List<Headset> list) {
            if(list==null)return null;
            var prior=list.FirstOrDefault(x=>x.Key==favorite);
            if(prior!=null)return prior;
            var named=list.Where(x=>AppleName(x.Name)).ToList();
            return named.Count==1 ? named[0]:null;
        }
        bool reading;
        HashSet<string> known=new HashSet<string>();
        async void CheckSavedAirPods() {
            if(reading || screen!="home")return;
            reading=true; int run=version;
            var list=await ReadList(); reading=false;
            if(run!=version || list==null)return;
            if(list.Any(x=>(AppleName(x.Name)||favorite==x.Key) && !known.Contains(x.Key)))Saved("");
            known=new HashSet<string>(list.Select(x=>x.Key));
        }
        async void QuickConnect() {
            Present();
            if(screen=="busy")return;
            int run=version;
            var h=Target(await ReadList());
            if(run!=version)return;
            if(h==null){Saved("请选择要连接的耳机。首次使用请先配对。");return;}
            if(h.Active)Saved("耳机已连接。");else Connect(h);
        }
        string oldStamp="";
        void Saved(string note) {
            Reset("saved"); oldStamp="";
            Text("已配对的耳机",49,24,Ink,true,false,38);
            Put(MakeButton("刷新",()=>RefreshSaved(), "plain",Retry),44,46,286,90);
            Paragraph(note!=""?note:"戴上耳机后点击“连接”。如果音频还在电脑上播放，请在声音设置里选择耳机。",95);
            ListArea(165,246); empty.Text="正在读取音频设备…";
            ActionButton("配对新耳机",Home,422,"main","\uE710");
            ActionButton("打开声音设置",()=>Settings(true),481,"plain",Speaker,45);
            RefreshSaved();
        }
        async void RefreshSaved() {
            if(reading || screen!="saved")return;
            reading=true; int run=version;
            var list=await ReadList(); reading=false;
            if(run!=version)return;
            DrawSaved(list);
        }
        void DrawSaved(List<Headset> list) {
            string stamp=list==null?"error":"saved:"+String.Join("|",list.Select(h=>h.Key+h.Name+h.IsDefault+h.Active));
            if(stamp==oldStamp)return; oldStamp=stamp;
            results.Children.Clear();
            empty.Visibility=(list==null || list.Count==0)?Visibility.Visible:Visibility.Collapsed;
            empty.Text=list==null?"无法读取音频设备，请检查 Windows 音频服务。":"没有可用的蓝牙耳机音频。\n刚完成配对时，请稍等片刻再刷新。";
            if(list==null)return;
            known=new HashSet<string>(list.Select(x=>x.Key));
            foreach(var h in list.OrderByDescending(x=>x.Key==favorite).ThenByDescending(x=>AppleName(x.Name)).ThenByDescending(x=>x.Active)){
                string stat=h.Active?(h.IsDefault?"已连接 · 默认输出":"已连接 · 非默认输出"):"未连接"+Suffix(h.Address);
                var row=DeviceRow(h.Name,stat,h.Active?"声音":"连接",h.Active,()=>{if(h.Active)Settings(true);else Connect(h);},true);
                results.Children.Add(row);
            }
        }
        async void Connect(Headset h) {
            if(screen=="busy")return;
            Busy("正在连接",h.Name,"请戴上耳机，并将它靠近电脑。\n如已连接手机，可先在手机上断开。");
            int run=version;
            try {
                var request=Task.Run(()=>BtAudio.Connect(h.Key));
                string err="";
                for(int i=0;i<20;i++){
                    await Task.Delay(700);
                    if(run!=version)return;
                    var list=await ReadList();
                    if(run!=version)return;
                    if(list!=null && list.Any(x=>x.Key==h.Key && x.Active)) {
                        SaveDevice(h);Saved("耳机已连接，音频状态如下。");return;
                    }
                    if(request.IsCompleted) {
                        err=await request;
                        if(err.Length>0 && i>3)break;
                    }
                }
                if(run==version)Notice("还没有连上",err!=""?err:"请戴上耳机，断开手机上的耳机连接后再试。","再试一次",()=>Connect(h));
            } catch {if(run==version)Notice("连接未完成","请检查蓝牙开关和耳机电量。","返回设备列表",()=>Saved(""));}
        }
    }
}

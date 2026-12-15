using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Atmos
{
    internal sealed class Desk
    {
        const string Key=@"Local\AtmosTemps.2516.0222.LakesideDesk.v1";
        static readonly string[] Weather={"Snow","Beach","Fire"};
        static readonly Brush[] Accent={ColorOf("#91CDFF"),ColorOf("#FFDC87"),ColorOf("#FF916C")};
        static readonly Brush Mint=ColorOf("#7FF3D8"),Amber=ColorOf("#FFDA8D"),Base=ColorOf("#32445D"),Muted=ColorOf("#ADBED6");
        static Brush ColorOf(string hex){
            var brush=new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();return brush;
        }
        static Stream Asset(string name)=>Assembly.GetExecutingAssembly().GetManifestResourceStream(name)
            ?? throw new IOException("Missing "+name);
        readonly Window desk;
        readonly Slider cpu,gpu;
        readonly Button[] presets;
        readonly DispatcherTimer refresh=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(120)};
        readonly EventWaitHandle focus;
        readonly EventWaitHandle shutdown;
        ControlLink link;
        int mode;
        bool syncing;
        long nextPing,nextConnect;
        T Get<T>(string name) where T:FrameworkElement=>(T)desk.FindName(name);
        Button Btn(string name)=>Get<Button>(name);
        TextBlock Label(string name)=>Get<TextBlock>(name);
        static string Degrees(int x)=>x>0?x+"°C":"––°C";
        static void Set(TextBlock label,string text){ if(label.Text!=text)label.Text=text; }
        static int Round(double x)=>(int)Math.Round(x);
        Desk(EventWaitHandle focusSignal,EventWaitHandle shutdownSignal=null) {
            focus=focusSignal;
            shutdown=shutdownSignal;
            using(var data=Asset("Panel.xaml"))desk=(Window)XamlReader.Load(data);
            using(var data=Asset("App.ico")){
                var icon=BitmapFrame.Create(data,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
                desk.Icon=icon;
            }
            cpu=Get<Slider>("Cpu");gpu=Get<Slider>("Gpu");
            presets=new[]{Btn("Snow"),Btn("Beach"),Btn("Fire")};
            Get<Grid>("TitleArea").MouseLeftButtonDown+=(_,e)=>{
                if(e.LeftButton==MouseButtonState.Pressed)desk.DragMove();
            };
            Btn("CloseButton").Click+=(_,_)=>desk.Close();
            Btn("Minimize").Click+=(_,_)=>desk.WindowState=WindowState.Minimized;
            presets[0].Click+=(_,_)=>Manual(37,29);
            presets[1].Click+=(_,_)=>Manual(58,46);
            presets[2].Click+=(_,_)=>Manual(81,76);
            Btn("Live").Click+=(_,_)=>Select(0);
            Btn("Cycle").Click+=(_,_)=>Select(mode==2?1:2);
            cpu.ValueChanged+=Changed;gpu.ValueChanged+=Changed;
            desk.Closed+=(_,_)=>{refresh.Stop();Disconnect();};
            refresh.Tick+=(_,_)=>Tick();
        }
        void Changed(object sender,RoutedPropertyChangedEventArgs<double> e) {
            if(!syncing)Select(1);
        }
        void SetSliders(int a,int b){
            syncing=true;
            try{
                if(a>0)cpu.Value=Math.Clamp(a,cpu.Minimum,cpu.Maximum);
                if(b>0)gpu.Value=Math.Clamp(b,gpu.Minimum,gpu.Maximum);
            } finally{syncing=false;}
            Set(Label("CpuValue"),Degrees(a));Set(Label("GpuValue"),Degrees(b));
        }
        void Manual(int a,int b){SetSliders(a,b);Select(1);}
        void Send(){
            link?.Request(mode,Round(cpu.Value),Round(gpu.Value));
            nextPing=Environment.TickCount64+600;
        }
        void Select(int selected){
            if(link==null)return;
            mode=selected;
            if(mode==1)SetSliders(Round(cpu.Value),Round(gpu.Value));
            Send();Tick();
        }
        void Disconnect(){
            if(link!=null){
                try {link.Request(0,0,0);} catch(IOException) {}
                link.Dispose();link=null;
            }
            mode=0;nextConnect=Environment.TickCount64+750;
        }
        void ShowMode(string text,Brush ink) {
            Set(Label("ModeLabel"),text);Label("ModeLabel").Foreground=ink;
            Get<System.Windows.Shapes.Ellipse>("Lamp").Fill=ink;
        }
        void Tick() {
            if(shutdown!=null&&shutdown.WaitOne(0)){desk.Close();return;}
            if(focus!=null&&focus.WaitOne(0)){
                desk.WindowState=WindowState.Normal;desk.Show();desk.Activate();
            }
            long now=Environment.TickCount64;
            if(link==null&&now>=nextConnect){
                try{link=focus==null?ControlLink.TestClient():ControlLink.Connect();mode=0;nextPing=0;}
                catch(Exception e) when(e is IOException || e is TimeoutException){nextConnect=now+1100;}
            }
            var state=link?.ReadStatus();
            var inputs=Get<StackPanel>("Inputs");
            if(state==null){
                if(link!=null)Disconnect();
                inputs.IsEnabled=false;ShowMode("Disconnected",Muted);
                Set(Label("Real"),"No LCD stream");
                Set(Label("Weather"),"Waiting for Lakeside");
                Set(Label("Next"),"");Get<Border>("Progress").Width=0;
                Set(Label("Help"),"Start Lakeside on the LCD to connect. This panel only controls the village display.");
                return;
            }
            inputs.IsEnabled=true;
            if(now>=nextPing)Send();
            int goal=state[5],target=state[6],remaining=state[7];
            bool sent=mode==state[0];
            if(mode!=1&&sent)SetSliders(state[1],state[2]);
            ShowMode(!sent?"Switching…":mode==0?(state[3]>0?"Live":"Waiting"):mode==1?"Simulated":"Auto cycle",mode==0&&state[3]>0?Mint:Amber);
            Set(Label("Real"),"Real     CPU "+Degrees(state[3])+"     GPU "+Degrees(state[4]));
            for(int i=0;i<3;i++)presets[i].BorderBrush=i==target?Accent[i]:Base;
            Btn("Live").IsEnabled=mode!=0;
            Btn("Cycle").Content=mode==2?"Hold values":"Play cycle";
            Set(Label("Weather"),Weather[goal]);
            Label("Weather").Foreground=Accent[goal];
            Set(Label("Next"),remaining>0?Weather[target]+" in "+(int)Math.Ceiling(remaining/1000.0)+"s":"6-second weather delay");
            var p=Get<Border>("Progress");
            p.Width=remaining>0?inputs.ActualWidth*Math.Clamp(1-remaining/6000.0,0,1):0;
            p.Background=Accent[target];
            Set(Label("Help"),mode==0?"Move a slider or choose a preset to simulate temperatures. Only the LCD will change.":
               "Only the LCD uses simulated temperatures. Close this panel to return to live readings.");
        }
        void Run(){Tick();refresh.Start();desk.ShowDialog();}
        void Snapshot(string path){
            desk.Measure(new Size(452,double.PositiveInfinity));
            var size=desk.DesiredSize;
            desk.Arrange(new Rect(0,0,452,size.Height));desk.UpdateLayout();
            var view=(FrameworkElement)desk.Content;
            view.Measure(new Size(452,double.PositiveInfinity));view.Arrange(new Rect(view.DesiredSize));view.UpdateLayout();
            Tick();view.UpdateLayout();
            var pic=new RenderTargetBitmap(452,(int)Math.Ceiling(view.ActualHeight),96,96,PixelFormats.Pbgra32);
            pic.Render(view);
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(pic));
            using var file=File.Create(path);png.Save(file);
        }
        void Test(){
            using var host=ControlLink.TestHost();
            void Check(int wanted,int a,int b){
                int[] req=host.ReadRequest();
                if(req[0]!=wanted || (wanted==1&&(req[1]!=a||req[2]!=b)))throw new Exception("Unexpected request "+string.Join(" ",req));
            }
            void Click(string name)=>Btn(name).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            host.Publish(0,36,24,36,24,0,0,0);Tick();Check(0,0,0);
            Click("Snow");Check(1,37,29);
            Click("Beach");Check(1,58,46);
            Click("Fire");Check(1,81,76);
            cpu.Value=60;gpu.Value=84;Check(1,60,84);
            host.Publish(1,60,84,36,24,0,2,2950);
            Snapshot("panel-test.png");
            cpu.Value=10;gpu.Value=99;Check(1,10,99);
            cpu.Value=100;gpu.Value=130;Check(1,100,130);
            host.Publish(1,100,130,113,104,0,2,2950);
            Snapshot("panel-high.png");
            if(Label("CpuValue").Text!="100°C"||Label("GpuValue").Text!="130°C")
                throw new Exception("Triple-digit readings did not reach the controls.");
            cpu.Value=130;gpu.Value=10;Check(1,130,10);
            link.Request(1,131,100);Check(0,0,0);
            link.Request(1,100,9);Check(0,0,0);
            Click("Cycle");Check(2,0,0);
            host.Publish(2,65,46,36,24,1,1,0);Tick();
            Click("Cycle");Check(1,65,46);
            Click("Live");Check(0,0,0);
            host.Publish(0,130,100,130,100,2,2,0);Tick();
            if(cpu.Value!=130||gpu.Value!=100)
                throw new Exception("Live triple-digit readings were clamped.");
            cpu.Value=129;Check(1,129,100);
            Click("Live");Check(0,0,0);
            host.Publish(0,36,24,36,24,0,0,0);Tick();
            Snapshot("panel-live.png");
            Click("Beach");Disconnect();Check(0,0,0);
        }
        [STAThread]
        static int Main(string[] args){
            try{
                if(args.Length==1&&args[0]=="--test"){new Desk(null).Test();return 0;}
                using var signal=new EventWaitHandle(false,EventResetMode.AutoReset,Key,out var first);
                if(!first){signal.Set();return 0;}
                using var stop=new EventWaitHandle(false,EventResetMode.ManualReset,@"Global\AtmosTemps.2516.0222.Exit."+Environment.ProcessId);
                new Desk(signal,stop).Run();
                return 0;
            }catch(Exception e){
                if(args.Length==0)MessageBox.Show(e.GetBaseException().Message,"Lakeside Controls",MessageBoxButton.OK,MessageBoxImage.Error);
                else Console.Error.WriteLine(e);
                return 1;
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace WhatThePort.App {
    public sealed class Panel {
        public Window Window;
        StackPanel body,footer;
        TextBlock title,status,message;
        Border messageBox;
        Button back,pin;
        readonly Store store;
        readonly string startupFolder,startupRegistryPath;
        readonly Scanner scanner=new Scanner();
        readonly DispatcherTimer timer=new DispatcherTimer();
        readonly DispatcherTimer releaseTimer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(30)};
        readonly Dictionary<string,DateTime> alerted=new Dictionary<string,DateTime>();
        readonly HashSet<string> selected=new HashSet<string>();
        readonly bool demo,snapshotMode;
        Settings settings;
        sealed class SettingsDraft {
            public string Language,Scan,Memory,Growth,Cpu,Idle,Cleanup,Terminal;
            public bool Notifications,AllListeners,Startup,InitialStartup,StartupMismatch,RebindStartup;
            public int Opacity,FontScale;
        }
        SettingsDraft settingsDraft;
        Strings strings;
        string stopDetails;
        Snapshot current=new Snapshot();
        string view="list",detailKey;
        bool scanning,acting,pinned,closing,processesExpanded,hotkeyRegistered,capturing;
        bool awaitingLaunchInteraction;
        bool releasingWindow;
        string pendingNotice;
        double preferredHeight {get{return settings.PanelHeight??594;}}
        double preferredWidth {get{return settings.PanelWidth??440;}}
        int rowIndex;
        DateTime snoozeUntil=DateTime.MinValue,cleanupAsked=DateTime.MinValue;
        TrayIcon tray;
        IntPtr handle;
        HwndSource notificationWindow;
        FontFamily mono;
        static readonly Dictionary<string,Brush> palette=new Dictionary<string,Brush>();
        sealed class ViewBookmark { public string Tag; public DateTime? ChartTime; public double Scroll; }
        ViewBookmark suspendedView;
        public Panel(bool isDemo,bool snapshot,string storageRoot=null,string language=null,string startupDirectory=null,string startupRegistryKey=null) {
            // This small, periodically updated panel does not need a GPU device
            // and its driver allocations. Set the preference before creating the window.
            RenderOptions.ProcessRenderMode=RenderMode.SoftwareOnly;
            demo=isDemo; snapshotMode=snapshot;
            startupFolder=startupDirectory??Environment.GetFolderPath(Environment.SpecialFolder.Startup);startupRegistryPath=startupRegistryKey??StartupRegistration.RunKey;
            store=new Store(storageRoot ?? (demo ? Path.Combine(Path.GetTempPath(),"WhatThePort-demo") : null));
            settings=demo?new Settings():store.LoadSettings();
            if(language!=null)settings.Language=language;
            settings.Validate();strings=new Strings(settings.Language);
            timer.Tick+=async delegate { await Refresh(); };
            timer.Interval=TimeSpan.FromSeconds(settings.ScanSeconds);
            releaseTimer.Tick+=delegate{SuspendWindow();};
            if(demo)current=Demo.Create();
            if(!snapshotMode)CreateTray();
            if(demo||snapshotMode){EnsureWindow();Render();}
            if(!String.IsNullOrEmpty(store.LastError))Notice(store.LastError);
        }
        public bool IsVisible {get{return Window!=null&&Window.IsVisible;}}
        void EnsureWindow(){
            if(Window!=null)return;
#if SINGLE_FILE
            foreach(var name in ResourceIntegrity.FontFiles){
                var resource=Application.GetResourceStream(new Uri("pack://application:,,,/WhatThePort;component/fonts/"+name.ToLowerInvariant(),UriKind.Absolute));
                if(resource==null)throw new IOException("Missing embedded font resource.");
                using(var stream=resource.Stream)ResourceIntegrity.Verify("assets/fonts/"+name,stream);
            }
            var fonts=new Uri("pack://application:,,,/WhatThePort;component/fonts/",UriKind.Absolute);
#else
            ResourceIntegrity.VerifyFontDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"fonts"));
            var fonts=new Uri(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"fonts")+Path.DirectorySeparatorChar);
#endif
            var resources=Application.Current.Resources;
            if(!resources.Contains("ToolTipText"))resources["ToolTipText"]=new ToolTipTextConverter();
            Window=(Window)Application.LoadComponent(new Uri("/WhatThePort;component/Shell.xaml",UriKind.Relative));
            Application.Current.MainWindow=Window;
            body=Find<StackPanel>("Body"); footer=Find<StackPanel>("Footer"); title=Find<TextBlock>("Title"); status=Find<TextBlock>("Status"); message=Find<TextBlock>("Message"); messageBox=Find<Border>("MessageBox"); back=Find<Button>("Back"); pin=Find<Button>("Pin");

            Window.FontFamily=new FontFamily(fonts,"./#Geist"); mono=new FontFamily(fonts,"./#Geist Mono");
            // Automatic tooltips outlive list items replaced by Refresh. Keep their
            // resources at application scope so detached popups never fall back to the OS theme.
            resources["ToolTipFont"]=Window.FontFamily;
            resources[typeof(ToolTip)]=Window.Resources[typeof(ToolTip)];
            Window.Resources.Remove(typeof(ToolTip));
            Find<Button>("Hide").Click+=delegate{Window.Hide();}; back.Click+=delegate{Back();};
            pin.Click+=delegate{pinned=!pinned; pin.Content=pinned?"◆":"◇"; pin.ToolTip=T(pinned?"Unpin panel":"Keep panel open");AutomationProperties.SetName(pin,(string)pin.ToolTip);};
            pin.Content=pinned?"◆":"◇";
            title.ToolTip=T("Move panel (Ctrl+Shift+arrows)");title.Cursor=Cursors.SizeAll;
            Find<Grid>("Header").MouseLeftButtonDown+=delegate(object sender,MouseButtonEventArgs e){if(e.OriginalSource==title||e.OriginalSource==sender)Window.DragMove();};
            Window.SizeChanged+=delegate{UpdateSparkWidth();};
            Window.PreviewKeyDown+=OnKey;
            Window.PreviewMouseDown+=delegate{awaitingLaunchInteraction=false;};
            Window.Deactivated+=OnDeactivated;
            Window.IsVisibleChanged+=delegate{if(IsVisible)releaseTimer.Stop();else if(!closing&&!releasingWindow){ReleaseTransientView();if(!demo&&!snapshotMode)releaseTimer.Start();}};
            Window.Closing+=delegate(object sender,System.ComponentModel.CancelEventArgs e){if(!closing&&!releasingWindow){e.Cancel=true;Window.Hide();}};
            Window.SourceInitialized+=delegate {
                HwndSource.FromHwnd(new WindowInteropHelper(Window).Handle).AddHook(Hook);
            };
            Notice(pendingNotice);
        }
        void SuspendWindow(){
            // Keep the native notification window alive; release an idle panel after 30s.
            if(acting)return;
            releaseTimer.Stop();
            if(demo||snapshotMode||Window==null||IsVisible||closing||view=="settings"||view=="links")return;
            ReleaseTransientView();releasingWindow=true;
            try {
                Window.Close();Application.Current.MainWindow=null;
                Window=null;body=null;footer=null;title=null;status=null;message=null;messageBox=null;back=null;pin=null;mono=null;
            } finally {releasingWindow=false;}
        }
        T Find<T>(string name) where T:FrameworkElement{return (T)Window.FindName(name);}
        static Brush B(string hex){Brush brush;if(!palette.TryGetValue(hex,out brush)){brush=(Brush)new BrushConverter().ConvertFromString(hex);brush.Freeze();palette.Add(hex,brush);}return brush;}
        string T(string value){return strings.T(value);}
        string F(string template,params object[] values){return strings.F(template,values);}
        TextBlock Text(string value,double size,string color,bool translate=true){return new TextBlock{Text=translate?T(value):value,FontSize=size,Foreground=B(color),VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};}
        TextBlock Mono(string value,double size,string color){var t=Text(value,size,color,false);t.FontFamily=mono;return t;}
        Button Button(string label,Action action,string tip){var b=new Button{Content=T(label),ToolTip=T(tip),Tag="action-"+(tip??label)};AutomationProperties.SetName(b,T(tip??label));b.Click+=delegate{Try(action);};return b;}
        void Try(Action action){try{action();}catch(FormatException){if(!demo)SecurityLog.Write(store.Root,SecurityEvent.ActionFailed);Notice("Enter valid numbers for the sampling and alert thresholds.");}catch(OverflowException){if(!demo)SecurityLog.Write(store.Root,SecurityEvent.ActionFailed);Notice("Enter valid numbers for the sampling and alert thresholds.");}catch(Exception e){if(!demo)SecurityLog.Write(store.Root,SecurityEvent.ActionFailed);Notice(e.Message);}}
        void Notice(string value){
            pendingNotice=value;if(Window==null)return;
            message.Text=strings.Error(value);messageBox.Visibility=String.IsNullOrEmpty(value)?Visibility.Collapsed:Visibility.Visible;
            if(!String.IsNullOrEmpty(value)){var peer=UIElementAutomationPeer.CreatePeerForElement(message);if(peer!=null)peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);}
        }
        void Rule(){body.Children.Add(new Border{Height=1,Background=B("#30343D"),Margin=new Thickness(-16,13,-16,9)});}
        void Caption(string label){body.Children.Add(new TextBlock{Text=T(label),FontSize=11,Foreground=B("#A4A6AF"),Margin=new Thickness(4,15,0,8)});}
        static void Cell(Grid grid,UIElement child,int column){Grid.SetColumn(child,column);grid.Children.Add(child);}
        Grid Columns(params double[] widths){var g=new Grid();foreach(var width in widths)g.ColumnDefinitions.Add(new ColumnDefinition{Width=width<0?new GridLength(1,GridUnitType.Star):new GridLength(width)});return g;}
        string Protection(Server s){return T(s.ProtectionReason??"This process is protected by the safety policy.");}
        string State(Server s){
            string state=s.Protected?T(s.CanForceStop?"Protected · manual stop only":"Protected process"):!String.IsNullOrEmpty(s.Warning)?strings.Error(s.Warning):(DateTime.UtcNow-s.LastActive).TotalMinutes>=1&&s.Connections==0&&s.Cpu<2?F("Idle {0} · no connections",strings.Duration(DateTime.UtcNow-s.LastActive)):F("up {0}",strings.Duration(DateTime.UtcNow-s.Started));
            return (s.Agent==null?"":F("Via {0}",s.Agent)+" · ")+state;
        }
        string ClientName(ConnectedApp client){return (client.Project??client.Name)+(client.Agent==null||client.Agent==client.Name?"":" · "+client.Agent);}
        public void Show(){Show(false);}
        public void ShowFromLaunch(){Show(false,true);}
        void Show(bool fromTray,bool fromLaunch=false){
            if(snapshotMode)return;
            EnsureWindow();releaseTimer.Stop();awaitingLaunchInteraction=fromLaunch;
            if(view=="list"||view=="detail"||view=="cleanup")Render();
            Place(true,fromTray);Window.Show();Place(true,fromTray);Window.Activate();Window.Focus();
            if(suspendedView!=null){var bookmark=suspendedView;suspendedView=null;RestoreView(bookmark);}
        }
        void OnDeactivated(object sender,EventArgs e){if(!closing&&!releasingWindow&&IsVisible&&!awaitingLaunchInteraction&&!pinned&&!snapshotMode&&!acting&&view!="settings"&&view!="links")Window.Hide();}
        void ReleaseTransientView(){
            // Lists and charts are reconstructed on opening. Keep unsaved forms intact.
            if(demo||snapshotMode||closing||Window==null||(view!="list"&&view!="detail"&&view!="cleanup")||body.Children.Count==0)return;
            var focused=(Keyboard.FocusedElement??FocusManager.GetFocusedElement(Window)) as DependencyObject;
            while(focused!=null&&!((focused as FrameworkElement)!=null&&((FrameworkElement)focused).Tag is string))focused=VisualTreeHelper.GetParent(focused);
            var chart=focused as Chart;
            suspendedView=new ViewBookmark{Tag=focused==null?null:((FrameworkElement)focused).Tag as string,ChartTime=chart==null?null:chart.SelectedTime,Scroll=Find<ScrollViewer>("Scroll").VerticalOffset};
            FocusManager.SetFocusedElement(Window,null);
            body.Children.Clear();footer.Children.Clear();
        }
        void Place(bool opening,bool fromTray=false){
            Point? saved=settings.PanelLeft.HasValue?(Point?)new Point(settings.PanelLeft.Value,settings.PanelBottom.Value):null;
            PanelPlacement.Place(Window,preferredHeight,saved,opening,fromTray,preferredWidth);
        }
        void ApplyFontScale(){
            double scale=(settingsDraft==null?settings.FontScale??100:settingsDraft.FontScale)/100.0;
            var current=body.LayoutTransform as ScaleTransform;
            if(current!=null&&Math.Abs(current.ScaleX-scale)<.00001)return;
            var transform=new ScaleTransform(scale,scale);transform.Freeze();
            foreach(var element in new FrameworkElement[]{body,footer,Find<StackPanel>("Summary"),messageBox,status})element.LayoutTransform=transform;
            Window.Resources["ControlHitSize"]=30/scale;
            Window.Resources["ButtonMinHeight"]=Math.Max(32,30/scale);
            Window.Resources["InputMinHeight"]=Math.Max(34,30/scale);
            Window.Resources["MarkerWidth"]=new GridLength(Math.Max(26,30/scale));
            title.FontSize=13*scale;
            UpdateSparkWidth();
        }
        void UpdateSparkWidth(){
            double scale=(settingsDraft==null?settings.FontScale??100:settingsDraft.FontScale)/100.0;
            Window.Resources["SparkWidth"]=new GridLength(Math.Max(20,Math.Min(96,20+(Window.Width/scale-344)/3)));
        }
        void ApplyOpacity(int opacity){
            var background=Find<Border>("PanelBackground");var brush=background.Background.Clone();brush.Opacity=opacity/100.0;background.Background=brush;
        }
        void RememberPosition(){
            settings.PanelWidth=Window.Width;settings.PanelHeight=Window.Height;
            var bounds=PanelPlacement.PhysicalBounds(Window);settings.PanelLeft=(int)Math.Round(bounds.Left);settings.PanelBottom=(int)Math.Round(bounds.Bottom);
            if(!demo)Try(delegate{store.SaveSettings(settings);});
        }
        public void Start(){
            // Program calls Start before Application.Run. Begin the first await
            // inside the dispatcher so its continuation returns to the UI thread.
            timer.Dispatcher.BeginInvoke(new Action(async delegate{
                if(closing||timer.IsEnabled)return;
                timer.Start();await Refresh();
            }));
        }
        public async Task Refresh(){
            if(demo||scanning||acting)return;scanning=true;
            try {
                if(snoozeUntil!=DateTime.MinValue&&DateTime.UtcNow>=snoozeUntil){snoozeUntil=DateTime.MinValue;UpdateSnoozeControls();UpdateTrayMenu();}
                Settings config=settings.Copy();var next=await Task.Run(()=>{lock(scanner)return scanner.Scan(config);});current=next;
                selected.RemoveWhere(k=>!current.Servers.Any(s=>s.Key==k&&!s.Protected));
                if(IsVisible&&(view=="list"||view=="detail"||view=="cleanup"))Render();else if(!IsVisible)ReleaseTransientView();
                UpdateTray(); CheckAlerts();
                if(settings.Cleanup=="Automatic"&&view!="settings"&&view!="cleanup") {
                    var targets=current.Servers.Where(s=>Policy.CleanupCandidate(s,settings,DateTime.UtcNow)).ToList();
                    if(targets.Count>0)await StopServers(targets,true);
                }
            }catch(Exception e){current.Error=e.Message;Notice("Scan unavailable. "+e.Message);}
            finally{scanning=false;}
        }
        void Navigate(string target){
            EnsureWindow();
            if(view=="settings"&&target=="settings"&&settingsDraft!=null)return;
            if(view=="settings"&&target!="settings"){
                settingsDraft=null;strings.Language=settings.Language;ApplyOpacity(settings.PanelOpacity??100);UpdateTrayMenu();
            }
            view=target;suspendedView=null;Notice(null);Render(true);
            if(IsVisible){
            if(view=="list"){var row=body.Children.OfType<Button>().FirstOrDefault(b=>(b.Tag as string)=="server-"+detailKey);if(row!=null){row.Focus();return;}}
            if(view=="settings"||view=="links"){var input=Descendants(body).OfType<TextBox>().FirstOrDefault();if(input!=null){input.Focus();return;}}
            back.Focus();
        }}
        void Back(){Navigate(view=="links"&&CurrentServer()!=null?"detail":"list");}
        void Render(bool resetView=false){
            if(Window==null)return;
            // Preserve keyboard focus and scroll position through live refreshes.
            var focusedElement=Keyboard.FocusedElement as DependencyObject;
            while(focusedElement!=null&&!((focusedElement as FrameworkElement)!=null&&((FrameworkElement)focusedElement).Tag is string))focusedElement=VisualTreeHelper.GetParent(focusedElement);
            string focused=focusedElement==null?null:((FrameworkElement)focusedElement).Tag as string;
            var focusedChart=focusedElement as Chart;DateTime? chartTime=focusedChart==null?null:focusedChart.SelectedTime;
            double offset=Find<ScrollViewer>("Scroll").VerticalOffset;
            if(suspendedView!=null){focused=suspendedView.Tag;chartTime=suspendedView.ChartTime;offset=suspendedView.Scroll;suspendedView=null;}
            if(resetView){focused=null;chartTime=null;offset=0;}
            body.Children.Clear();footer.Children.Clear();Find<StackPanel>("Summary").Children.Clear();
            Find<StackPanel>("Summary").Visibility=view=="list"||view=="cleanup"?Visibility.Visible:Visibility.Collapsed;
            back.Content=view=="list"?(object)DotGrid():"‹";back.IsEnabled=true;back.FontSize=25;back.Foreground=B("#A4A6AF");
            AutomationProperties.SetName(back,T(view=="list"?"Servers home":view=="links"?"Back to server":"Back to servers"));back.ToolTip=T(view=="list"?"Servers home":view=="links"?"Back to server":"Back to servers (Esc)");
            ApplyFontScale();ApplyOpacity(settingsDraft==null?settings.PanelOpacity??100:settingsDraft.Opacity);
            pin.ToolTip=T(pinned?"Unpin panel":"Keep panel open");AutomationProperties.SetName(pin,(string)pin.ToolTip);Find<Button>("Hide").ToolTip=T("Hide to tray (Esc)");AutomationProperties.SetName(Find<Button>("Hide"),T("Hide to tray"));
            title.ToolTip=T("Move panel (Ctrl+Shift+arrows)");Window.Language=XmlLanguage.GetLanguage(strings.Language=="ko"?"ko-KR":"en-US");
            status.Text=demo?T("DEMO · SAMPLE DATA · NO SYSTEM ACTIONS"):null;status.Visibility=demo?Visibility.Visible:Visibility.Collapsed;
            if(view=="detail")Detail();else if(view=="cleanup")List(true);else if(view=="settings")SettingsView();else if(view=="links")LinksView();else List(false);
            if(capturing||!Window.IsVisible){Window.Height=preferredHeight;Window.Width=preferredWidth;}
            Window.Title=view=="list"?"What the Port":title.Text+" · What the Port";
            var bookmark=new ViewBookmark{Tag=focused,ChartTime=chartTime,Scroll=offset};
            if(IsVisible)RestoreView(bookmark);else suspendedView=bookmark;
        }
        void RestoreView(ViewBookmark bookmark){
            Window.UpdateLayout();
            if(bookmark.Tag!=null)foreach(var element in Descendants(Window).OfType<FrameworkElement>())if((element.Tag as string)==bookmark.Tag){if(element is Chart&&bookmark.ChartTime.HasValue)((Chart)element).SelectTime(bookmark.ChartTime.Value);element.Focus();element.BringIntoView();break;}
            Find<ScrollViewer>("Scroll").ScrollToVerticalOffset(bookmark.Scroll);
        }
        static IEnumerable<DependencyObject> Descendants(DependencyObject root){for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++){var child=VisualTreeHelper.GetChild(root,i);yield return child;foreach(var node in Descendants(child))yield return node;}}
        void Summary(bool cleanup){
            var body=Find<StackPanel>("Summary");
            var targets=current.Servers.Where(s=>selected.Contains(s.Key)).ToList();
            long value=cleanup?targets.Sum(s=>s.Memory):current.ServerMemory;
            var heading=Columns(-1,-1);heading.Margin=new Thickness(3,6,3,12);
            var amount=new StackPanel{Orientation=Orientation.Horizontal};string[] parts=Format.Total(value).Split(' ');
            amount.Children.Add(Mono(parts[0],30,"#F5F5F7"));amount.Children.Add(new TextBlock{Text=" "+parts[1],FontFamily=mono,FontSize=12,Foreground=B("#9396A2"),VerticalAlignment=VerticalAlignment.Bottom,Margin=new Thickness(0,0,0,6)});
            Cell(heading,amount,0);var cpu=Text(cleanup?F("freed by stopping {0}",targets.Count):F("CPU (servers)  {0}",Format.Percent(current.Cpu)),11,"#A4A6AF");cpu.HorizontalAlignment=HorizontalAlignment.Right;Cell(heading,cpu,1);body.Children.Add(heading);
            var bar=new Grid{Height=7,Margin=new Thickness(3,0,3,11),ClipToBounds=true};double total=Math.Max(1,current.TotalMemory);double available=Math.Max(0,current.FreeMemory);double used=Math.Min(total-available,current.ServerMemory);double scale=current.ServerMemory>0?Math.Max(0,used)/current.ServerMemory:1;
            foreach(var s in current.Servers)Segment(bar,s.Memory*scale,Format.PortColor(s.Port));
            Segment(bar,Math.Max(0,total-available-used),"#454852");Segment(bar,available,"#2A2E37");body.Children.Add(bar);
            var legend=Text(F("■ Servers {0}   ▪ Other {1}   ▪ Free {2}",Format.Total(current.ServerMemory),Format.Total(Math.Max(0,current.TotalMemory-current.FreeMemory-current.ServerMemory)),Format.Total(current.FreeMemory)),10,"#A4A6AF");legend.Margin=new Thickness(3,0,0,0);legend.ToolTip=F("Resident working set; shared pages may appear in more than one process. System RAM: {0}",Format.Total(current.TotalMemory));body.Children.Add(legend);
        }
        static void Segment(Grid bar,double value,string color){if(value<=0)return;bar.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(value,GridUnitType.Star)});var segment=new Border{Background=B(color),CornerRadius=new CornerRadius(1),Margin=new Thickness(0,0,1,0)};Cell(bar,segment,bar.ColumnDefinitions.Count-1);}
        void List(bool cleanup){
            title.Text=T(cleanup?"Clean up":"What the Port");Summary(cleanup);if(current.Servers.Count>0)Rule();
            if(current.Servers.Count==0){
                var empty=new StackPanel{Tag="empty-state",Margin=new Thickness(4,12,4,12)};
                empty.Children.Add(new TextBlock{Text=T(current.Error!=null?"Scan unavailable":settings.AllListeners?"No listening ports":"No servers match this filter"),FontSize=15,FontWeight=FontWeights.Medium,TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center});
                if(current.Error==null&&!settings.AllListeners){
                    var more=Button("Show all user listeners",delegate{settings.AllListeners=true;Task ignored=Refresh();Render();},"Include custom executables and other local apps");more.Margin=new Thickness(0,18,0,0);more.Content=new TextBlock{Text=T("Show all user listeners"),TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center};empty.Children.Add(more);
                }
                body.Children.Add(empty);
            }
            for(int i=0;i<current.Servers.Count;i++){Server s=current.Servers[i];int index=i;body.Children.Add(ServerRow(s,cleanup,index));}
            if(cleanup){
                var note=Text("Stopping ends the selected process trees immediately.",10,"#A4A6AF");note.Margin=new Thickness(4,10,0,0);body.Children.Add(note);
                note.TextWrapping=TextWrapping.Wrap;
                var buttons=Columns(80,-1);var cancel=Button("Cancel",delegate{Navigate("list");},"Cancel cleanup");cancel.Margin=new Thickness(0,0,8,0);Cell(buttons,cancel,0);
                var targets=current.Servers.Where(s=>selected.Contains(s.Key)&&!s.Protected).ToList();
                var stop=Button(F(targets.Count==1?"Stop {0} server · free {1}":"Stop {0} servers · free {1}",targets.Count,Format.Bytes(targets.Sum(s=>s.Memory))),async delegate{await StopServers(targets,false);},"Stop selected server process trees");stop.Background=B("#FF453A");stop.IsEnabled=targets.Count>0&&!acting&&current.Error==null;Cell(buttons,stop,1);footer.Children.Add(buttons);
            }else{
                var buttons=Columns(-1,36);int count=current.Servers.Count(s=>Policy.CleanupCandidate(s,settings,DateTime.UtcNow));
                var clean=Button(T("Clean up")+(count>0?"  "+count:""),EnterCleanup,"Select servers to stop (C)");clean.HorizontalAlignment=HorizontalAlignment.Left;clean.IsEnabled=current.Servers.Count>0&&current.Error==null;Cell(buttons,clean,0);
                var gear=Button("\uE713",delegate{Navigate("settings");},"Settings (Ctrl+,)");gear.FontFamily=new FontFamily("Segoe MDL2 Assets");gear.Background=Brushes.Transparent;gear.FontSize=16;gear.Padding=new Thickness(0);Cell(buttons,gear,1);footer.Children.Add(buttons);
                if(!String.IsNullOrEmpty(stopDetails)){var results=Button("Stop result details",ShowStopDetails,"Stop result details");results.Margin=new Thickness(0,6,0,0);footer.Children.Add(results);}
            }
        }
        UIElement ServerRow(Server s,bool cleanup,int index){
            var row=Columns(26,65,-1,38,64);row.Height=68;row.Margin=new Thickness(0,0,0,1);row.Tag="row-"+s.Key;
            row.ColumnDefinitions[0].SetResourceReference(ColumnDefinition.WidthProperty,"MarkerWidth");row.ColumnDefinitions[3].SetResourceReference(ColumnDefinition.WidthProperty,"SparkWidth");
            foreach(double height in new[]{16.0,22,16,14})row.RowDefinitions.Add(new RowDefinition{Height=new GridLength(height)});
            if(cleanup){var check=new CheckBox{Height=28,HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Center,IsChecked=selected.Contains(s.Key),IsEnabled=!s.Protected,ToolTip=null};check.SetResourceReference(FrameworkElement.WidthProperty,"ControlHitSize");ToolTipService.SetShowOnDisabled(check,true);check.Tag="select-"+s.Key;AutomationProperties.SetName(check,F("Select server {0}",s.Port)+(s.Protected?" · "+Protection(s):""));AutomationProperties.SetHelpText(check,s.Protected?Protection(s):T("Stop selected server process trees"));check.Click+=delegate{if(check.IsChecked==true)selected.Add(s.Key);else selected.Remove(s.Key);Render();};Cell(row,check,0);}
            else if(s.Protected){var shield=Text("◇",14,"#A4A6AF");shield.Margin=new Thickness(4,0,0,0);AutomationProperties.SetName(shield,Protection(s));Cell(row,shield,0);}
            var port=Mono(":"+s.Port,13,Format.PortColor(s.Port));port.FontWeight=FontWeights.Medium;port.Margin=new Thickness(0,0,3,0);Cell(row,port,1);
            var name=Text(s.Name,13,"#F5F5F7",false);name.FontWeight=FontWeights.Medium;name.Margin=new Thickness(0,0,10,0);Cell(row,name,2);
            var meta=Text(State(s),10,s.Warning==null?"#A4A6AF":"#FFB224");meta.Margin=new Thickness(0,0,10,0);AutomationProperties.SetHelpText(meta,s.Protected?Protection(s):State(s));Cell(row,meta,2);
            var chart=new Chart{Tag="chart-spark-"+s.Key,Samples=s.History,Spark=true,Height=20,VerticalAlignment=VerticalAlignment.Center,Stroke=(Color)ColorConverter.ConvertFromString(s.Warning==null?"#B7BAC4":"#FFB224")};Cell(row,chart,3);
            var memory=Mono(Format.Bytes(s.Memory),11,s.Warning==null?"#DADCE4":"#FFB224");memory.HorizontalAlignment=HorizontalAlignment.Right;memory.Margin=new Thickness(0,0,2,0);Cell(row,memory,4);
            foreach(UIElement element in row.Children){Grid.SetRow(element,1);}Grid.SetRow(meta,2);
            if(s.Clients.Count>0){var clients=Text(F("Connected: {0}",String.Join(", ",s.Clients.Select(ClientName).Distinct())),10,"#7DDBE0",false);Cell(row,clients,2);Grid.SetRow(clients,3);Grid.SetColumnSpan(clients,3);AutomationProperties.SetName(clients,clients.Text);}
            if(cleanup)return new Border{Padding=new Thickness(4,1,4,1),Child=row};
            var button=Button("",delegate{rowIndex=index;detailKey=s.Key;Navigate("detail");},F("{0} · port {1} · {2} · {3}",s.Name,s.Port,Format.Bytes(s.Memory),State(s)));button.Content=row;button.Padding=new Thickness(3,0,3,0);button.HorizontalContentAlignment=HorizontalAlignment.Stretch;button.Background=Brushes.Transparent;button.Tag="server-"+s.Key;AutomationProperties.SetHelpText(button,s.Protected?Protection(s):State(s));
            button.ToolTip=null;button.GotKeyboardFocus+=delegate{rowIndex=index;};
            return button;
        }
        Server CurrentServer(){return current.Servers.FirstOrDefault(s=>s.Key==detailKey);}
        void Detail(){
            Server s=CurrentServer();if(s==null){view="list";List(false);Notice("That server has stopped.");return;}
            title.Text=s.Name;
            var top=Columns(-1,34);top.Margin=new Thickness(3,1,3,7);
            var identity=new StackPanel();identity.Children.Add(Mono(":"+s.Port,29,Format.PortColor(s.Port)));identity.Children.Add(Text(F("Running for {0}",strings.Duration(DateTime.UtcNow-s.Started)),11,"#A4A6AF"));Cell(top,identity,0);
            var stop=Button("■",delegate{ConfirmStop(s);},s.Protected?"Protected server":"Stop server");stop.Background=B("#3B2528");stop.Foreground=B("#FF6961");stop.Padding=new Thickness(0);stop.Height=34;stop.VerticalAlignment=VerticalAlignment.Center;stop.IsEnabled=!s.Protected&&!acting&&current.Error==null;Cell(top,stop,1);body.Children.Add(top);Rule();
            if(s.Protected){
                ToolTipService.SetShowOnDisabled(stop,true);stop.ToolTip=Protection(s);AutomationProperties.SetHelpText(stop,Protection(s));
                var explanation=new StackPanel();var heading=Text(s.CanForceStop?"Protected · manual stop only":"Protected process",12,"#FFCF83");heading.FontWeight=FontWeights.Medium;explanation.Children.Add(heading);
                explanation.Children.Add(new TextBlock{Text=ToolTipTextConverter.Sentences(Protection(s)),FontSize=12,Foreground=B("#DADCE4"),TextWrapping=TextWrapping.Wrap,LineHeight=18,Margin=new Thickness(0,6,0,0)});
                if(s.CanForceStop){var force=Button("Force stop…",delegate{ConfirmForceStop(s);},"Force stop protected listener");force.IsEnabled=!acting&&current.Error==null;force.HorizontalAlignment=HorizontalAlignment.Left;force.Background=B("#71343B");force.Margin=new Thickness(0,10,0,0);explanation.Children.Add(force);}
                body.Children.Add(new Border{Tag="protection-reason",Background=B("#2C2C2D"),BorderBrush=B("#5C5140"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(7),Padding=new Thickness(12,10,12,10),Margin=new Thickness(3,0,3,12),Child=explanation});
            }
            var link=demo?Demo.LinkFor(s):store.LinkFor(s);
            Property("Started via",s.Agent??s.Processes.First().Name,null);
            Property("Session",link!=null&&!String.IsNullOrEmpty(link.Session)?link.Agent+" · "+link.Session:T("Not linked"),delegate{Navigate("links");});
            Property("Branch",s.Branch??T("No Git branch"),null);
            Property("Folder",s.Folder??T("Unavailable for this process"),delegate{RunAction("terminal");});
            Property("Ports",F("{0}   ·   {1} connections",String.Join(", ",s.Ports),s.Connections),null);
            Property("Connected apps",s.Clients.Count==0?T("No identified local apps"):String.Join("\n",s.Clients.Select(c=>ClientName(c)+"   #"+c.Pid+"   ·   "+c.Connections)),null);
            var processes=new Expander{Header=F("Processes   ·   {0}   ·   {1}",s.Processes.Count,Format.Bytes(s.Memory)),Foreground=B("#B7BAC4"),FontSize=12,Margin=new Thickness(3,0,3,8),IsExpanded=processesExpanded};
            processes.Tag="processes";AutomationProperties.SetName(processes,(string)processes.Header);AutomationProperties.SetAutomationId(processes,(string)processes.Tag);
            var nodes=new StackPanel();
            Action loadProcesses=delegate{
                if(nodes.Children.Count>0)return;
                foreach(var p in s.Processes){var item=Text(new string(' ',p.Depth*2)+p.Name+"   #"+p.Pid+"   "+Format.Bytes(p.Memory),11,"#A4A6AF");item.Margin=new Thickness(12,6,0,2);nodes.Children.Add(item);}
            };
            processes.Expanded+=delegate{processesExpanded=true;loadProcesses();};
            processes.Collapsed+=delegate{processesExpanded=false;nodes.Children.Clear();};
            if(processesExpanded)loadProcesses();
            processes.Content=nodes;body.Children.Add(processes);
            Rule();
            MetricTitle("Memory",Format.Bytes(s.Memory),s.Warning==null?"#F5F5F7":"#FFB224");
            body.Children.Add(new Chart{UiLanguage=settings.Language,Tag="chart-memory",Samples=s.History,Threshold=settings.MemoryGB*Format.GB,Height=121,Stroke=(Color)ColorConverter.ConvertFromString(s.Warning==null?"#DADCE4":"#FFB224")});
            MetricTitle("CPU",Format.Percent(s.Cpu),"#F5F5F7");body.Children.Add(new Chart{UiLanguage=settings.Language,Tag="chart-cpu",Samples=s.History,Cpu=true,Height=115,Stroke=(Color)ColorConverter.ConvertFromString(Format.PortColor(s.Port))});
            Rule();
            bool hasSession=link!=null&&!String.IsNullOrEmpty(link.Session),hasPreview=link!=null&&!String.IsNullOrEmpty(link.Preview);
            var actions=Columns(-1,40,hasSession?40:0,hasPreview?40:0,64);var open=Button(F("Open\n:{0}",s.Port),delegate{RunAction("open");},"Open local server (O)");open.Content=new TextBlock{Text=F("Open\n:{0}",s.Port),TextAlignment=TextAlignment.Center};open.Padding=new Thickness(4,7,4,7);open.Background=B("#F5F5F7");open.Foreground=B("#111318");open.Margin=new Thickness(0,0,6,0);Cell(actions,open,0);
            string[] keys={"terminal","session","preview"},labels={">_","A","↗"},tips={"Open project in terminal (T)","Resume linked agent session (A)","Open Vercel preview (V)"};
            for(int i=0;i<3;i++){if(i==1&&!hasSession||i==2&&!hasPreview)continue;string action=keys[i];var b=Button(labels[i],delegate{RunAction(action);},tips[i]);b.Padding=new Thickness(0);b.Margin=new Thickness(2,0,0,0);Cell(actions,b,i+1);}
            var links=Button("Links",delegate{Navigate("links");},"Manage project links and copy local URL");links.ToolTip=null;links.Padding=new Thickness(0);links.Margin=new Thickness(2,0,0,0);Cell(actions,links,4);footer.Children.Add(actions);
        }
        void MetricTitle(string label,string value,string color){var row=Columns(64,-1);row.Margin=new Thickness(3,4,3,2);Cell(row,Text(label,12,"#A4A6AF"),0);Cell(row,Mono(value,12,color),1);body.Children.Add(row);}
        void Property(string key,string value,Action action){var row=Columns(88,-1);row.Margin=new Thickness(3,4,3,4);Cell(row,Text(key,11,"#A4A6AF"),0);if(action==null){var t=Text(value,12,"#DADCE4",false);t.ToolTip=value;Cell(row,t,1);}else{var b=Button(value,action,value);b.Tag="property-"+key;b.HorizontalContentAlignment=HorizontalAlignment.Left;b.Background=Brushes.Transparent;b.MinHeight=24;b.Padding=new Thickness(0);var t=Text(value,12,"#DADCE4",false);b.Content=t;Cell(row,b,1);}body.Children.Add(row);}
        void EnterCleanup(){selected.Clear();foreach(var s in current.Servers.Where(s=>Policy.CleanupCandidate(s,settings,DateTime.UtcNow)))selected.Add(s.Key);Navigate("cleanup");}
        Window ForceStopWindow(Server s){
            var node=s.Processes.OrderBy(p=>p.Depth).First();
            var dialog=new Window{Owner=Window,Title=T("Force stop"),Width=Math.Min(Window.ActualWidth,460),MaxHeight=Math.Max(240,PanelPlacement.WorkArea(Window).Height-24),SizeToContent=SizeToContent.Height,WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,AllowsTransparency=true,Background=Brushes.Transparent,Foreground=B("#F5F5F7"),FontFamily=Window.FontFamily,WindowStartupLocation=WindowStartupLocation.CenterOwner,ShowInTaskbar=false};
            dialog.Resources.MergedDictionaries.Add(Window.Resources);
            var layout=new DockPanel{Margin=new Thickness(16),LayoutTransform=body.LayoutTransform};
            var heading=Text("Force stop",17,"#F5F5F7");heading.Margin=new Thickness(0,0,0,12);DockPanel.SetDock(heading,Dock.Top);layout.Children.Add(heading);
            var content=new StackPanel();
            content.Children.Add(new TextBlock{Text=F("Process: {0} · PID {1}\nPorts: {2}",node.Name,node.Pid,String.Join(", ",s.Ports)),FontSize=12,Foreground=B("#DADCE4"),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,12)});
            content.Children.Add(new TextBlock{Text=T("This immediately stops only the listening process. Unsaved work or database writes may be lost, and its app may close. Child processes remain running."),FontSize=12,Foreground=B("#FFCF83"),TextWrapping=TextWrapping.Wrap,LineHeight=19});
            var input=Input(F("Type port {0} to confirm",s.Port),"",content);input.Tag="force-port";input.Style=(Style)Window.FindResource(typeof(TextBox));AutomationProperties.SetAutomationId(input,"force-port");
            var buttons=Columns(90,-1);buttons.Margin=new Thickness(0,14,0,0);DockPanel.SetDock(buttons,Dock.Bottom);
            var cancel=Button("Cancel",dialog.Close,"Cancel force stop");cancel.IsCancel=true;cancel.Margin=new Thickness(0,0,8,0);Cell(buttons,cancel,0);
            string port=s.Port.ToString(CultureInfo.InvariantCulture);
            var confirm=Button("Force stop",delegate{if(input.Text.Trim()==port)dialog.DialogResult=true;},"Confirm force stop");confirm.IsEnabled=false;confirm.IsDefault=true;confirm.Background=B("#B63740");Cell(buttons,confirm,1);
            foreach(var button in new[]{cancel,confirm})button.Style=(Style)Window.FindResource(typeof(Button));
            input.TextChanged+=delegate{confirm.IsEnabled=input.Text.Trim()==port;};
            layout.Children.Add(buttons);layout.Children.Add(new ScrollViewer{Content=content,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
            dialog.Content=new Border{Background=B("#1C2029"),BorderBrush=B("#555B68"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(14),Child=layout};
            dialog.ContentRendered+=delegate{input.Focus();};return dialog;
        }
        void ConfirmForceStop(Server s){
            if(acting||!s.CanForceStop)return;
            acting=true;bool confirmed=false;Window dialog=null;
            try{dialog=ForceStopWindow(s);confirmed=dialog.ShowDialog()==true;}finally{if(dialog!=null)dialog.Close();acting=false;}
            if(confirmed){Task ignored=StopServers(new List<Server>{s},false,true);}
        }
        void ConfirmStop(Server s){
            acting=true;bool confirmed=false;
            try { confirmed=MessageBox.Show(Window,F("Stop :{0} and its {1} process(es)?\n\nThis ends the process tree immediately.",s.Port,s.Processes.Count),T("Stop server"),MessageBoxButton.OKCancel,MessageBoxImage.Warning)==MessageBoxResult.OK; }
            finally{acting=false;}
            if(confirmed){Task ignored=StopServers(new List<Server>{s},false);}
        }
        async Task StopServers(List<Server> targets,bool automatic,bool force=false){
            if(acting)return;
            if(force&&automatic){if(!demo)SecurityLog.Write(store.Root,SecurityEvent.ServerStopRejected);Notice("Force stop is manual only.");return;}
            if(demo){foreach(var s in targets)current.Servers.Remove(s);Navigate("list");Notice("Demo: selected servers removed. No processes were stopped.");return;}
            acting=true;
            try {
                Settings config=settings.Copy();
                var result=await Task.Run(()=>{lock(scanner){
                    // Re-scan immediately before every stop; no cached selection can authorize a new PID.
                    Snapshot fresh=scanner.Scan(config);var outcomes=new List<StopResult>();var notes=new List<string>();
                    foreach(var target in targets){var live=fresh.Servers.FirstOrDefault(s=>s.Key==target.Key);if(live==null||force&&!live.Ports.Contains(target.Port)){notes.Add(F(":{0} · no longer listening (already stopped or changed).",target.Port));continue;}if(automatic&&!Policy.CleanupCandidate(live,config,DateTime.UtcNow)){notes.Add(F(":{0} · automatic cleanup skipped after recheck.",target.Port));continue;}outcomes.Add(force?ProcessControl.ForceStopDetailed(live,Native.ForceStop):ProcessControl.StopDetailed(live,Native.Stop));}
                    return Tuple.Create(scanner.Scan(config),outcomes,notes);
                }});
                foreach(var outcome in result.Item2)SecurityLog.Write(store.Root,outcome.ListenerStopped&&outcome.Errors.Count==0?SecurityEvent.ServerStopCompleted:SecurityEvent.ServerStopFailed);
                if(result.Item3.Count>0)SecurityLog.Write(store.Root,SecurityEvent.ServerStopSkipped);
                var summaries=result.Item2.Select(r=>strings.StopSummary(r)).Concat(result.Item3).ToList();
                if(force&&result.Item2.Any(r=>r.ListenerStopped))summaries.Add(T("Only the listening process was stopped. Child processes remain running."));
                var details=new List<string>();foreach(var outcome in result.Item2){details.Add(strings.StopSummary(outcome));foreach(var error in outcome.Errors){int split=error.IndexOf(": ",StringComparison.Ordinal);details.Add(split<0?strings.Error(error):error.Substring(0,split+2)+strings.Error(error.Substring(split+2)));}if(outcome.Skipped>0)details.Add(F("Protected processes skipped: {0}.",outcome.Skipped));}
                if(force&&result.Item2.Any(r=>r.ListenerStopped))details.Add(T("Only the listening process was stopped. Child processes remain running."));
                details.AddRange(result.Item3);if(result.Item2.Any(r=>r.ListenerStopped&&r.Errors.Count>0))details.Add(T("A server disappears when it stops listening, even if a child could not be stopped."));
                stopDetails=String.Join("\n",details);
                current=result.Item1;if(!automatic)Navigate("list");else Render();
                string text=String.Join("\n",summaries.Take(2));if(summaries.Count>2||result.Item2.Any(r=>r.Errors.Count>0))text+="\n"+T("Stop result details");
                if(automatic)Notify("Automatic clean up",text);else Notice(text);
                UpdateTray();
            }catch(Exception e){SecurityLog.Write(store.Root,SecurityEvent.ServerStopFailed);Notice("Could not stop servers. "+e.Message);}finally{acting=false;}
        }
        Window StopDetailsWindow(){
            var dialog=new Window{Owner=Window,Title=T("Stop result details"),Width=Math.Min(Window.ActualWidth,440),Height=300,WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,AllowsTransparency=true,Background=Brushes.Transparent,Foreground=B("#F5F5F7"),FontFamily=Window.FontFamily,WindowStartupLocation=WindowStartupLocation.CenterOwner,ShowInTaskbar=false};
            var layout=new DockPanel{Margin=new Thickness(16)};
            var heading=Text("Stop result details",16,"#F5F5F7");heading.Margin=new Thickness(2,2,2,14);DockPanel.SetDock(heading,Dock.Top);layout.Children.Add(heading);
            var close=Button("Close",dialog.Close,"Close");close.Style=(Style)Window.FindResource(typeof(Button));close.Margin=new Thickness(0,12,0,0);DockPanel.SetDock(close,Dock.Bottom);layout.Children.Add(close);
            var text=new TextBox{Text=stopDetails,Style=(Style)Window.FindResource(typeof(TextBox)),IsReadOnly=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Background=B("#202530"),Foreground=B("#F5F5F7"),BorderThickness=new Thickness(0),Padding=new Thickness(10),FontSize=12};AutomationProperties.SetName(text,T("Stop result details"));layout.Children.Add(text);
            dialog.Content=new Border{CornerRadius=new CornerRadius(16),BorderBrush=B("#53555E"),BorderThickness=new Thickness(1),Background=B("#1C2029"),Child=layout};
            heading.MouseLeftButtonDown+=delegate{dialog.DragMove();};
            dialog.PreviewKeyDown+=delegate(object sender,KeyEventArgs e){if(e.Key==Key.Escape)dialog.Close();};
            return dialog;
        }
        void ShowStopDetails(){
            var dialog=StopDetailsWindow();
            acting=true;try{dialog.ShowDialog();}finally{acting=false;}
        }
        void RunAction(string action){
            var s=CurrentServer();if(s==null)return;
            if(demo){Notice(F("Demo: {0} action simulated.",action));return;}
            var link=store.LinkFor(s);
            if(action=="open")Launchers.OpenLocal(s);
            else if(action=="terminal")Launchers.Terminal(s.Folder,settings.Terminal,null);
            else if(action=="session"){if(link==null||String.IsNullOrEmpty(link.Session))Notice("Register this server's exact session ID to resume it.");else Launchers.Terminal(s.Folder,settings.Terminal,link);}
            else if(action=="preview"){if(link==null||String.IsNullOrEmpty(link.Preview))Notice("Register the Vercel preview URL for this project.");else Launchers.OpenPreview(link);}
        }
        TextBox Input(string label,string value,StackPanel target=null){
            var host=target??body;
            host.Children.Add(new TextBlock{Text=T(label),FontSize=11,Foreground=B("#A4A6AF"),Margin=new Thickness(4,15,3,8),TextWrapping=TextWrapping.Wrap,MinHeight=target==null?0:32});
            var input=new TextBox{Tag="input-"+label,Text=value??"",Height=34,VerticalContentAlignment=VerticalAlignment.Center,Padding=new Thickness(9,2,9,2),Margin=new Thickness(3,0,3,0)};AutomationProperties.SetName(input,T(label));host.Children.Add(input);return input;
        }
        ComboBox Select(string label,string value,params string[] choices){Caption(label);var combo=new ComboBox{Tag="select-"+label,ItemsSource=choices,SelectedItem=value,Margin=new Thickness(3,0,3,0)};AutomationProperties.SetName(combo,T(label));body.Children.Add(combo);return combo;}
        CheckBox Check(string label,bool value){var check=new CheckBox{Tag="check-"+label,Content=T(label),IsChecked=value,Margin=new Thickness(3,15,0,0)};AutomationProperties.SetName(check,T(label));body.Children.Add(check);return check;}
        void SettingsView(){
            string executable=System.Reflection.Assembly.GetEntryAssembly().Location;
            if(settingsDraft==null){
                bool registered=!demo&&StartupRegistration.IsEnabled(startupFolder,startupRegistryPath);
                settingsDraft=new SettingsDraft{Language=settings.Language,Scan=settings.ScanSeconds.ToString(),Memory=settings.MemoryGB.ToString(CultureInfo.InvariantCulture),Growth=settings.GrowthMB.ToString(),Cpu=settings.CpuPercent.ToString(),Idle=settings.IdleHours.ToString(CultureInfo.InvariantCulture),Notifications=settings.Notifications,Cleanup=settings.Cleanup,Terminal=settings.Terminal,AllListeners=settings.AllListeners,Startup=registered,InitialStartup=registered,StartupMismatch=registered&&!StartupRegistration.UsesExecutable(executable,startupRegistryPath),Opacity=settings.PanelOpacity??100,FontScale=settings.FontScale??100};
            }
            var draft=settingsDraft;
            title.Text=T("Settings");
            var language=Select("LANGUAGE / 언어",draft.Language=="ko"?"한국어":"English","한국어","English");
            Caption("FONT SIZE");var fontCaption=(TextBlock)body.Children[body.Children.Count-1];fontCaption.Text+=" · "+draft.FontScale+"%";
            var fontScale=new Slider{Minimum=80,Maximum=125,Value=draft.FontScale,TickFrequency=5,IsSnapToTickEnabled=true,SmallChange=5,LargeChange=10,Margin=new Thickness(3,0,3,0),Tag="font-scale"};fontScale.SetResourceReference(FrameworkElement.MinHeightProperty,"ControlHitSize");AutomationProperties.SetName(fontScale,T("FONT SIZE"));AutomationProperties.SetAutomationId(fontScale,(string)fontScale.Tag);body.Children.Add(fontScale);
            fontScale.ToolTip=draft.FontScale+"%";fontScale.ValueChanged+=delegate{draft.FontScale=(int)fontScale.Value;fontCaption.Text=T("FONT SIZE")+" · "+draft.FontScale+"%";fontScale.ToolTip=draft.FontScale+"%";ApplyFontScale();};
            var fields=new UniformGrid{Columns=2};var cells=new StackPanel[4];for(int i=0;i<4;i++){cells[i]=new StackPanel();fields.Children.Add(cells[i]);}body.Children.Add(fields);
            var scan=Input("SAMPLE INTERVAL · seconds (1–30)",draft.Scan,cells[0]);
            var memory=Input("MEMORY ALERT · GB",draft.Memory,cells[1]);
            var growth=Input("GROWTH ALERT · MB / 10 min (0 = off)",draft.Growth,cells[2]);
            var cpu=Input("CPU ALERT · % of this computer",draft.Cpu,cells[3]);
            var notify=Check("Desktop notifications",draft.Notifications);
            string[] modes={"Off","Ask","Automatic"};var cleanup=Select("AUTOMATIC CLEAN UP",T(draft.Cleanup),modes.Select(T).ToArray());
            var idle=Input("IDLE THRESHOLD · hours (0.05–720)",draft.Idle);
            AutomationProperties.SetHelpText(cleanup,T("Only continuously observed idle servers are eligible. Protected and alerting servers are never stopped automatically."));
            var terminal=Select("PREFERRED TERMINAL",draft.Terminal,"PowerShell","Windows Terminal");
            var all=Check("Show all user TCP listeners",draft.AllListeners);
            var startupRow=Columns(-1,46);startupRow.Margin=new Thickness(3,18,3,0);Cell(startupRow,Text("Start when I sign in to Windows",12,"#F5F5F7"),0);
            var startup=new ToggleButton{Tag="startup",Style=(Style)Window.FindResource("Switch"),IsChecked=draft.Startup};AutomationProperties.SetName(startup,T("Start when I sign in to Windows"));Cell(startupRow,startup,1);body.Children.Add(startupRow);
            if(draft.StartupMismatch){
                Button rebind=null;
                rebind=Button("Use this version at sign-in",delegate{draft.RebindStartup=true;rebind.IsEnabled=false;},"Use this version at sign-in");
                rebind.Tag="startup-rebind";
                string registeredFile=StartupRegistration.RegisteredFileName(startupRegistryPath);
                if(!String.IsNullOrEmpty(registeredFile)){
                    rebind.ToolTip=F("Currently registered: {0}",registeredFile);
                    AutomationProperties.SetHelpText(rebind,(string)rebind.ToolTip);
                }
                rebind.Margin=new Thickness(3,4,3,0);
                rebind.IsEnabled=!draft.RebindStartup;
                rebind.Visibility=draft.Startup?Visibility.Visible:Visibility.Collapsed;
                startup.Checked+=delegate{rebind.Visibility=Visibility.Visible;};
                startup.Unchecked+=delegate{rebind.Visibility=Visibility.Collapsed;};
                body.Children.Add(rebind);
            }
            startup.Checked+=delegate{draft.Startup=true;};startup.Unchecked+=delegate{draft.Startup=false;};
            Caption("BACKGROUND OPACITY");var opacityCaption=(TextBlock)body.Children[body.Children.Count-1];opacityCaption.Text+=" · "+draft.Opacity+"%";
            var opacity= new Slider{Minimum=40,Maximum=100,Value=draft.Opacity,TickFrequency=5,IsSnapToTickEnabled=true,Margin=new Thickness(3,0,3,0),Tag="opacity"};opacity.SetResourceReference(FrameworkElement.MinHeightProperty,"ControlHitSize");AutomationProperties.SetName(opacity,T("BACKGROUND OPACITY"));AutomationProperties.SetAutomationId(opacity,(string)opacity.Tag);body.Children.Add(opacity);
            opacity.ToolTip=draft.Opacity+"%";opacity.ValueChanged+=delegate{draft.Opacity=(int)opacity.Value;opacityCaption.Text=T("BACKGROUND OPACITY")+" · "+draft.Opacity+"%";opacity.ToolTip=draft.Opacity+"%";ApplyOpacity(draft.Opacity);};
            var snooze=Button(SnoozeLabel(),ToggleSnooze,"Pause or resume resource notifications");snooze.Margin=new Thickness(3,18,3,4);body.Children.Add(snooze);
            var position=Button("Reset panel position",delegate{settings.PanelLeft=null;settings.PanelBottom=null;if(!demo)store.SaveSettings(settings);Place(true);Notice("Panel position reset.");},"Reset panel position to primary monitor");position.Margin=new Thickness(3,8,3,4);body.Children.Add(position);
            var buttons=Columns(90,-1);var cancel=Button("Cancel",delegate{Navigate("list");},"Discard changes");cancel.Margin=new Thickness(0,0,8,0);Cell(buttons,cancel,0);
            var save=Button("Save preferences",delegate{
                var next=new Settings{Language=(string)language.SelectedItem=="English"?"en":"ko",ScanSeconds=Int32.Parse(scan.Text,CultureInfo.InvariantCulture),MemoryGB=Double.Parse(memory.Text,CultureInfo.InvariantCulture),GrowthMB=Int32.Parse(growth.Text,CultureInfo.InvariantCulture),CpuPercent=Int32.Parse(cpu.Text,CultureInfo.InvariantCulture),IdleHours=Double.Parse(idle.Text,CultureInfo.InvariantCulture),Notifications=notify.IsChecked==true,Cleanup=modes[cleanup.SelectedIndex],Terminal=(string)terminal.SelectedItem,AllListeners=all.IsChecked==true};
                next.PanelLeft=settings.PanelLeft;next.PanelBottom=settings.PanelBottom;next.PanelWidth=settings.PanelWidth;next.PanelHeight=settings.PanelHeight;next.PanelOpacity=draft.Opacity;next.FontScale=draft.FontScale;next.Validate();
                if(!demo){
                    store.SaveSettings(next,repair:true);
                    try{if(draft.Startup!=draft.InitialStartup||(draft.Startup&&draft.RebindStartup))StartupRegistration.Set(draft.Startup,executable,startupFolder,startupRegistryPath);}
                    catch{store.SaveSettings(settings);throw;}
                }
                if(!demo)SecurityLog.Write(store.Root,SecurityEvent.PreferencesSaved);settings=next;strings.Language=settings.Language;UpdateTrayMenu();timer.Interval=TimeSpan.FromSeconds(settings.ScanSeconds);Navigate("list");Notice(demo?"Demo preferences applied for this session.":"Preferences saved.");
            },"Save preferences");save.Background=B("#F5F5F7");save.Foreground=B("#111318");Cell(buttons,save,1);footer.Children.Add(buttons);
            language.SelectionChanged+=delegate{
                string chosen=(string)language.SelectedItem=="English"?"en":"ko";if(chosen==draft.Language)return;
                // Keep raw text, including incomplete numeric input, outside the rebuilt controls.
                draft.Language=chosen;draft.Scan=scan.Text;draft.Memory=memory.Text;draft.Growth=growth.Text;draft.Cpu=cpu.Text;draft.Idle=idle.Text;
                draft.Notifications=notify.IsChecked==true;draft.AllListeners=all.IsChecked==true;draft.Cleanup=modes[cleanup.SelectedIndex];draft.Terminal=(string)terminal.SelectedItem;
                language.IsDropDownOpen=false;strings.Language=chosen;Render();Notice(pendingNotice);UpdateTrayMenu();
            };
        }
        void ToggleSnooze(){
            bool paused=DateTime.UtcNow<snoozeUntil;snoozeUntil=paused?DateTime.MinValue:DateTime.UtcNow.AddHours(1);
            UpdateSnoozeControls();
            UpdateTrayMenu();Notice(paused?"Alerts resumed.":"Alerts snoozed for one hour.");
        }
        string SnoozeLabel(){return DateTime.UtcNow<snoozeUntil?F("Resume alerts · paused until {0}",snoozeUntil.ToLocalTime().ToString("HH:mm")):T("Snooze alerts for 1 hour");}
        void UpdateSnoozeControls(){
            if(body==null)return;
            var snooze=Descendants(body).OfType<Button>().FirstOrDefault(b=>(string)b.Tag=="action-Pause or resume resource notifications");if(snooze!=null)snooze.Content=SnoozeLabel();
        }
        void LinksView(){
            var s=CurrentServer();if(s==null){Navigate("list");return;}title.Text=T("Project links");var link=demo?Demo.LinkFor(s):store.LinkFor(s);
            var context=Columns(-1,70);context.Margin=new Thickness(3,6,3,0);Cell(context,Text(s.Name,13,"#F5F5F7",false),0);var port=Mono(":"+s.Port,13,Format.PortColor(s.Port));port.HorizontalAlignment=HorizontalAlignment.Right;Cell(context,port,1);body.Children.Add(context);
            var folder=Input("PROJECT FOLDER",s.Folder);var agent=Select("AGENT",link==null?"Codex":link.Agent??"Codex","Codex","Claude Code");
            var session=Input("SESSION ID",link==null?"":link.Session);var preview=Input("VERCEL PREVIEW URL",link==null?"":link.Preview);
            var copy=Button(F("Copy {0}",s.Url),delegate{if(demo)Notice("Demo: URL copy simulated.");else{Clipboard.SetText(s.Url);Notice("Local URL copied.");}},"Copy local server URL");copy.Margin=new Thickness(3,22,3,0);body.Children.Add(copy);
            var buttons=Columns(90,-1);var cancel=Button("Cancel",delegate{Navigate("detail");},"Back to server");cancel.Margin=new Thickness(0,0,8,0);Cell(buttons,cancel,0);
            var save=Button("Save links",delegate{if(demo){Navigate("detail");Notice("Demo: project links simulated.");return;}var item=new ProjectLink{Folder=folder.Text.Trim(),Port=s.Port,Agent=(string)agent.SelectedItem,Session=session.Text.Trim(),Preview=preview.Text.Trim()};item.Validate();if(!String.IsNullOrEmpty(s.Folder)&&!String.Equals(s.Folder.TrimEnd('\\'),item.Folder.TrimEnd('\\'),StringComparison.OrdinalIgnoreCase))throw new ArgumentException("The folder must match this server's detected project folder.");store.SaveLink(item);Navigate("detail");Notice("Project links saved.");},"Save project links");save.Background=B("#F5F5F7");save.Foreground=B("#111318");Cell(buttons,save,1);footer.Children.Add(buttons);
        }
        void OnKey(object sender,KeyEventArgs e){
            awaitingLaunchInteraction=false;
            if(Keyboard.Modifiers==(ModifierKeys.Control|ModifierKeys.Shift)&&(e.Key==Key.Left||e.Key==Key.Right||e.Key==Key.Up||e.Key==Key.Down)){
                Window.Left+=(e.Key==Key.Left?-20:e.Key==Key.Right?20:0);Window.Top+=(e.Key==Key.Up?-20:e.Key==Key.Down?20:0);Place(false);RememberPosition();e.Handled=true;return;
            }
            var combo=Keyboard.FocusedElement as ComboBox;if(e.Key==Key.Escape&&combo!=null&&combo.IsDropDownOpen)return;
            if(e.Key==Key.Escape){if(view=="list")Window.Hide();else Back();e.Handled=true;return;}
            if(e.Key==Key.OemComma&&Keyboard.Modifiers==ModifierKeys.Control){Navigate("settings");e.Handled=true;return;}
            if(Keyboard.FocusedElement is TextBox||Keyboard.FocusedElement is ComboBox||Keyboard.Modifiers!=ModifierKeys.None)return;
            if(view=="list"&&(e.Key==Key.Down||e.Key==Key.Up)){rowIndex=Math.Max(0,Math.Min(current.Servers.Count-1,rowIndex+(e.Key==Key.Down?1:-1)));if(current.Servers.Count>0){string tag="server-"+current.Servers[rowIndex].Key;foreach(var b in body.Children.OfType<Button>())if((b.Tag as string)==tag)b.Focus();}e.Handled=true;}
            else if(view=="list"&&e.Key==Key.C){EnterCleanup();e.Handled=true;}
            else if(view=="detail"){string action=e.Key==Key.O?"open":e.Key==Key.T?"terminal":e.Key==Key.A?"session":e.Key==Key.V?"preview":null;if(action!=null){Try(delegate{RunAction(action);});e.Handled=true;}}
        }
        IntPtr Hook(IntPtr hwnd,int msg,IntPtr wparam,IntPtr lparam,ref bool handled){
            if(Window!=null&&hwnd==new WindowInteropHelper(Window).Handle){
                if(msg==0x0084){
                    // LPARAM carries signed physical coordinates, including monitors left of the primary.
                    long packed=lparam.ToInt64();var point=Window.PointFromScreen(new Point(unchecked((short)packed),unchecked((short)(packed>>16))));
                    bool left=point.X<10,right=point.X>=Window.ActualWidth-10,top=point.Y<10,bottom=point.Y>=Window.ActualHeight-10;
                    int hit=top?(left?13:right?14:12):bottom?(left?16:right?17:15):left?10:right?11:0;
                    if(hit!=0){handled=true;return new IntPtr(hit);}
                }
                if(msg==0x0232)Try(delegate{PanelPlacement.Place(Window,Window.Height,null,false,false,Window.Width);RememberPosition();});
            }
            if(msg==0x0312||msg==0x8001){if(IsVisible)Window.Hide();else Show();handled=true;}
            // Re-evaluate after Windows has applied taskbar, display or DPI changes.
            if(!snapshotMode&&(msg==0x001A||msg==0x007E||msg==0x02E0))
                Application.Current.Dispatcher.BeginInvoke(new Action(delegate{if(IsVisible&&!closing)Place(false);}));
            return IntPtr.Zero;
        }
        void CreateTray(){
            notificationWindow=new HwndSource(new HwndSourceParameters("What the Port notifications"){Width=0,Height=0,WindowStyle=unchecked((int)0x80000000),ExtendedWindowStyle=0x80});
            handle=notificationWindow.Handle;notificationWindow.AddHook(Hook);
            if(!demo){hotkeyRegistered=Native.RegisterHotKey(handle,1,0x4003,0x50);if(!hotkeyRegistered)Notice("Ctrl+Alt+P is already in use. Open the panel from its tray icon.");}
            tray=new TrayIcon(notificationWindow);
            tray.Click+=delegate{if(IsVisible)Window.Hide();else Show(true);};
            UpdateTrayMenu();
            tray.BalloonClick+=delegate{Show();};
        }
        void UpdateTrayMenu(){
            if(tray==null)return;
            tray.SetMenu(new[]{T("Open What the Port")+" v"+AppVersion.Current+"\tCtrl+Alt+P",T("Clean up…"),T("Settings…"),T(DateTime.UtcNow<snoozeUntil?"Resume alerts":"Snooze alerts for 1 hour"),null,T("Quit")},delegate(int item){if(item==0)Show();else if(item==1){EnterCleanup();Show();}else if(item==2){Navigate("settings");Show();}else if(item==3){ToggleSnooze();if(IsVisible)return;if(settings.Notifications)tray.Notify(T("What the Port"),T(DateTime.UtcNow<snoozeUntil?"Alerts snoozed for one hour.":"Alerts resumed."));}else if(item==5)Quit();});UpdateTray();
        }
        static UIElement DotGrid(){var canvas=new Canvas{Width=19,Height=19};for(int y=0;y<4;y++)for(int x=0;x<4;x++){var dot=new System.Windows.Shapes.Ellipse{Width=3,Height=3,Fill=B("#FFB224")};Canvas.SetLeft(dot,x*5);Canvas.SetTop(dot,y*5);canvas.Children.Add(dot);}return canvas;}
        void UpdateTray(){if(tray==null)return;tray.Update("What the Port · "+F("{0} servers · monitoring",current.Servers.Count)+" · "+Format.Total(current.ServerMemory),current.Servers.Any(s=>s.Warning!=null));}
        void Notify(string heading,string text){if(tray!=null&&settings.Notifications&&DateTime.UtcNow>=snoozeUntil)tray.Notify(T(heading),strings.Error(text));}
        void CheckAlerts(){
            DateTime now=DateTime.UtcNow;
            foreach(var s in current.Servers.Where(s=>s.Warning!=null)){DateTime last;if(!alerted.TryGetValue(s.Key,out last)||(now-last).TotalMinutes>=15){Notify(":"+s.Port+" · "+s.Name,s.Warning);alerted[s.Key]=now;}}
            foreach(var key in alerted.Keys.Where(k=>!current.Servers.Any(s=>s.Key==k)).ToList())alerted.Remove(key);
            int count=current.Servers.Count(s=>Policy.CleanupCandidate(s,settings,now));if(settings.Cleanup=="Ask"&&count>0&&(now-cleanupAsked).TotalHours>=1){Notify("Clean up",F("{0} idle server(s) are ready to clean up. Open Clean up to review.",count));cleanupAsked=now;}
        }
        public void Quit(){closing=true;timer.Stop();releaseTimer.Stop();if(handle!=IntPtr.Zero&&!demo)Native.UnregisterHotKey(handle,1);if(tray!=null)tray.Dispose();if(Window!=null)Window.Close();if(notificationWindow!=null)notificationWindow.Dispose();Application.Current.Shutdown();}
        public async Task<bool> LiveSmoke(string report){
            settings=new Settings{Notifications=false,Cleanup="Off"};
            EnsureWindow();
            IntPtr panelHandle=new WindowInteropHelper(Window).EnsureHandle();
            await Refresh();await Task.Delay(300);await Refresh();
            bool ok=current.Error==null&&current.TotalMemory>0&&tray!=null&&tray.Visible&&handle!=IntPtr.Zero&&panelHandle!=IntPtr.Zero;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(report)));
            File.WriteAllText(report,"result="+(ok?"PASS":"FAIL")+"\ntray="+(tray!=null&&tray.Visible)+"\nhotkey="+hotkeyRegistered+"\nwindowHandle="+(panelHandle!=IntPtr.Zero)+"\nservers="+current.Servers.Count+"\ntotalMemory="+current.TotalMemory+"\nerror="+(current.Error??"none")+"\n");
            Quit();return ok;
        }
        public void CaptureAll(string directory){
            Directory.CreateDirectory(directory);capturing=true;pinned=true;Window.Left=30;Window.Top=30;Window.Show();
            foreach(string page in new[]{"list-small","list-large","list","detail","cleanup","settings","settings-startup","links","empty"}){
                settings.PanelWidth=page=="list-small"?344:page=="list-large"?560:440;settings.PanelHeight=page=="list-small"?460:page=="list-large"?720:594;
                current=Demo.Create();detailKey=current.Servers[0].Key;selected.Clear();if(page=="cleanup")selected.Add(current.Servers[4].Key);if(page=="empty")current.Servers.Clear();Navigate(page=="empty"||page.StartsWith("list")?"list":page=="settings-startup"?"settings":page);
                Window.UpdateLayout();Find<ScrollViewer>("Scroll").ScrollToTop();Window.UpdateLayout();
                if(page=="settings-startup"){Find<ScrollViewer>("Scroll").ScrollToBottom();Window.UpdateLayout();}
                Window.Dispatcher.Invoke(DispatcherPriority.ContextIdle,new Action(delegate{}));
                var bitmap=new RenderTargetBitmap((int)(Window.ActualWidth*1.5),(int)(Window.ActualHeight*1.5),144,144,PixelFormats.Pbgra32);bitmap.Render((Visual)Window.Content);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using(var file=File.Create(Path.Combine(directory,page+".png")))encoder.Save(file);
            }
            Quit();
        }
    }
}

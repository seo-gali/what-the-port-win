using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace WhatThePort.App {
    public sealed partial class Panel {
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
            public bool? PauseAlerts;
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
        Button Button(string label,Action action,string tip){
            string text=T(label),name=T(tip??label);
            var button=new Button{Content=text,Tag="action-"+(tip??label)};
            if(name!=text)button.ToolTip=name;
            AutomationProperties.SetName(button,name);
            button.Click+=delegate{Try(action);};
            return button;
        }
        void Primary(Button button){
            button.Background=B("#8CE5DB");
            button.Foreground=B("#0F2025");
            button.FontWeight=FontWeights.Medium;
        }
        void Try(Action action){try{action();}catch(FormatException){if(!demo)SecurityLog.Write(store.Root,SecurityEvent.ActionFailed);Notice("Enter valid numbers for the sampling and alert thresholds.");}catch(OverflowException){if(!demo)SecurityLog.Write(store.Root,SecurityEvent.ActionFailed);Notice("Enter valid numbers for the sampling and alert thresholds.");}catch(Exception e){if(!demo)SecurityLog.Write(store.Root,SecurityEvent.ActionFailed);Notice(e.Message);}}
        void Notice(string value){
            pendingNotice=value;if(Window==null)return;
            message.Text=strings.Error(value);messageBox.Visibility=String.IsNullOrEmpty(value)?Visibility.Collapsed:Visibility.Visible;
            if(!String.IsNullOrEmpty(value)){var peer=UIElementAutomationPeer.CreatePeerForElement(message);if(peer!=null)peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);}
        }
        void Rule(){body.Children.Add(new Border{Height=1,Background=B("#30343D"),Margin=new Thickness(-16,12,-16,4)});}
        void Caption(string label){body.Children.Add(new TextBlock{Text=T(label),FontSize=11,Foreground=B("#A4A6AF"),Margin=new Thickness(4,11,0,6)});}
        static void Cell(Grid grid,UIElement child,int column){Grid.SetColumn(child,column);grid.Children.Add(child);}
        Grid Columns(params double[] widths){var g=new Grid();foreach(var width in widths)g.ColumnDefinitions.Add(new ColumnDefinition{Width=width<0?new GridLength(1,GridUnitType.Star):new GridLength(width)});return g;}
        string Protection(Server s){return T(s.ProtectionReason??"This process is protected by the safety policy.");}
        string State(Server s){
            string state=s.Protected?T(s.CanForceStop?"Protected · manual stop only":"Protected process"):!String.IsNullOrEmpty(s.Warning)?strings.Error(s.Warning):(DateTime.UtcNow-s.LastActive).TotalMinutes>=1&&s.Connections==0&&s.Cpu<2?F("Idle {0} · no connections",strings.Duration(DateTime.UtcNow-s.LastActive)):F("up {0}",strings.Duration(DateTime.UtcNow-s.Started));
            return String.IsNullOrEmpty(s.Agent)?state:s.Agent+" · "+state;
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
            Find<StackPanel>("Summary").Children.Clear();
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
            double width=Window.Width/scale;
            bool compact=width<390;
            Window.Resources["SparkWidth"]=new GridLength(compact?0:Math.Min(96,48+(width-390)/4));
            Window.Resources["SparkColumn"]=compact?1:3;
            Window.Resources["SparkRow"]=compact?2:1;
            Window.Resources["SparkHeight"]=compact?13.0:20.0;
        }
        void ApplyOpacity(int opacity){
            var background=Find<Border>("PanelBackground");
            double value=opacity/100.0;
            if(background.Background.Opacity==value)return;
            if(background.Background.IsFrozen)background.Background=background.Background.Clone();
            background.Background.Opacity=value;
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
        void RefreshVisibleServers(){
            if(!IsVisible)ReleaseTransientView();
            else if(view=="list"||view=="detail"||view=="cleanup")Render();
        }
        public async Task Refresh(){
            if(demo||scanning||acting||closing)return;
            scanning=true;
            try {
                if(snoozeUntil!=DateTime.MinValue&&DateTime.UtcNow>=snoozeUntil){snoozeUntil=DateTime.MinValue;UpdateSnoozeControls();UpdateTrayMenu();}
                Settings source, config;
                Snapshot next;
                do {
                    source=settings;
                    config=source.Copy();
                    next=await Task.Run(()=>{lock(scanner)return scanner.Scan(config);});
                    if(closing||acting)return;
                } while(source!=settings||config.AllListeners!=settings.AllListeners);
                if(selected.Count>0){
                    var previous=current.Servers.Where(s=>selected.Contains(s.Key)).ToDictionary(s=>s.Key);
                    selected.IntersectWith(next.Servers.Where(s=>{
                        Server before;
                        return previous.TryGetValue(s.Key,out before) && ProcessControl.SameStopTarget(before,s,false);
                    }).Select(s=>s.Key));
                }
                current=next;
                RefreshVisibleServers();
                UpdateTray(); CheckAlerts();
                if(settings.Cleanup=="Automatic"&&view!="settings"&&view!="cleanup") {
                    var targets=current.Servers.Where(s=>Policy.CleanupCandidate(s,settings,DateTime.UtcNow)).ToList();
                    if(targets.Count>0)await StopServers(targets,true);
                }
            }catch(Exception e){
                current.Error=e.Message;
                RefreshVisibleServers();
                Notice("Scan unavailable. "+e.Message);
            }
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
            if(view=="detail"&&CurrentServer()==null){Navigate("list");Notice("That server has stopped.");return;}
            var focusedElement=Keyboard.FocusedElement as DependencyObject;
            while(focusedElement!=null&&!((focusedElement as FrameworkElement)!=null&&((FrameworkElement)focusedElement).Tag is string))focusedElement=VisualTreeHelper.GetParent(focusedElement);
            string focused=focusedElement==null?null:((FrameworkElement)focusedElement).Tag as string;
            var focusedChart=focusedElement as Chart;DateTime? chartTime=focusedChart==null?null:focusedChart.SelectedTime;
            double offset=Find<ScrollViewer>("Scroll").VerticalOffset;
            var review=view=="cleanup"&&!resetView?footer.Children.OfType<ScrollViewer>().FirstOrDefault():null;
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
            if(review!=null && review.VerticalOffset>0){
                var updated=footer.Children.OfType<ScrollViewer>().FirstOrDefault();
                if(updated!=null)updated.ScrollToVerticalOffset(review.VerticalOffset);
            }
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
        void RunAction(string action){
            var s=CurrentServer();if(s==null)return;
            if(demo){Notice(F("Demo: {0} action simulated.",action));return;}
            if(action=="open"){Launchers.OpenLocal(s);return;}
            if(action=="terminal"){Launchers.Terminal(s.Folder,settings.Terminal,null);return;}
            string linkError;
            var link=store.LinkFor(s,out linkError);
            if(link==null && linkError!=null){Notice(linkError);return;}
            if(action=="session"){if(link==null||String.IsNullOrEmpty(link.Session))Notice("Register this server's exact session ID to resume it.");else Launchers.Terminal(s.Folder,settings.Terminal,link);}
            else if(action=="preview"){if(link==null||String.IsNullOrEmpty(link.Preview))Notice("Register the Vercel preview URL for this project.");else Launchers.OpenPreview(link);}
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
            if(alerted.Count>0){
                var live=new HashSet<string>(current.Servers.Select(s=>s.Key));
                foreach(var key in alerted.Keys.Where(k=>!live.Contains(k)).ToList())alerted.Remove(key);
            }
            if(!settings.Notifications||now<snoozeUntil)return;
            foreach(var s in current.Servers.Where(s=>s.Warning!=null)){DateTime last;if(!alerted.TryGetValue(s.Key,out last)||(now-last).TotalMinutes>=15){Notify(":"+s.Port+" · "+s.Name,s.Warning);alerted[s.Key]=now;}}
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

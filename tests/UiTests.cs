using System;
using Microsoft.Win32;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WhatThePort.App;

public static class UiTests {
    static int passed,failed;
    static WhatThePort.App.Panel panel;
    static Window window;
    [STAThread] public static int Main(string[] args){
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        try{
            PlacementTests();
            panel=new WhatThePort.App.Panel(true,true,null,"en");window=panel.Window;window.Opacity=0;window.ShowActivated=false;window.Show();
            NativePlacementTests();
            var bounds=PanelPlacement.Calculate(PanelPlacement.WorkArea(window),new Size(440,594),null);
            window.Left=bounds.Left;window.Top=bounds.Top;window.Width=bounds.Width;window.Height=bounds.Height;
            double bottom=bounds.Bottom;
            // Exercise actual WPF templates invisibly; every operation uses isolated demo data.
            Layout();Check("list starts with five servers",Rows().Count()==5);
            HeaderTests();
            NavigationLayoutTests();
            ResponsiveSizingTests();
            EmptyStateTests();
            CleanupReviewTests();
            SnoozePreferenceTests();
            ChartRangeTests();
            ForceStopTests();
            MotionTests();
            ToolTipTests();
            KeyboardTests();
            CheckNames("list controls have screen reader names");
            Click(Rows().First());Check("row opens server detail",Title()=="menubar port monitor");
            CheckPlacement("detail grows upward with visible footer",bottom);
            Check("detail has memory and CPU charts",All(Body()).OfType<Chart>().Count()==2);
            CaptureVisual((FrameworkElement)window.Content,"detail-compact");
            ProcessDetailsLoadingTests();
            CheckNames("detail controls have screen reader names");
            Check("window title identifies current screen",window.Title.Contains(Title()));
            Click(ByName("Open local server (O)"));Check("demo blocks external URL",Message().Contains("simulated"));
            Click(ByName("Open project in terminal (T)"));Check("demo blocks terminal launch",Message().Contains("terminal"));
            Click(ByName("Resume linked agent session (A)"));Check("demo blocks agent launch",Message().Contains("session"));
            Click(ByName("Open Vercel preview (V)"));Check("demo blocks preview launch",Message().Contains("preview"));
            Click(ByName("Manage project links and copy local URL"));Check("project links screen opens",Title()=="Project links");
            CheckNames("link fields and buttons have screen reader names");
            CheckPlacement("links preserve bottom and footer",bottom);
            Click(ByName("Save project links"));Check("demo links save returns to detail",Title()=="menubar port monitor"&&Message().Contains("simulated"));
            CheckPlacement("detail return preserves bottom",bottom);
            Click((Button)window.FindName("Back"));Click(ByName("Select servers to stop (C)"));Check("cleanup view opens",Title()=="Clean up");
            CheckNames("cleanup controls have screen reader names");
            CheckPlacement("cleanup preserves bottom and footer",bottom);
            var checks=All(Body()).OfType<CheckBox>().ToList();Check("idle cleanup candidates preselected",checks.Count(c=>c.IsChecked==true)==2);
            var first=checks.First();first.IsChecked=true;Click(first);Check("cleanup selection updates stop count",ByName("Stop selected server process trees").Content.ToString().StartsWith("Stop 3 servers"));
            Check("changing selection retains the focused checkbox and other server controls",All(Body()).OfType<CheckBox>().SequenceEqual(checks));
            Click(ByName("Stop selected server process trees"));Check("demo cleanup removes only selection",Title()=="What the Port"&&Rows().Count()==2&&Message().Contains("No processes"));
            Click(ByName("Settings (Ctrl+,)"));Check("settings view opens",Title()=="Settings");
            CheckNames("settings controls have screen reader names");
            CheckPlacement("settings fit work area with visible save button",bottom);
            var scroll=(ScrollViewer)window.FindName("Scroll");scroll.ApplyTemplate();var scrollbar=ScrollBarFrom(scroll);Check("compact scrollbar width",scrollbar!=null&&scrollbar.Width==5);
            Check("long settings content scrolls within panel",scroll.ScrollableHeight>0);
            var sample=All(Body()).OfType<TextBox>().First();sample.Text="0";Click(ByName("Save preferences"));Check("invalid preferences stay on settings",Title()=="Settings"&&Message().Contains("thresholds"));
            var notice=(TextBlock)window.FindName("Message");Check("error text exposed as screen reader live region",AutomationProperties.GetLiveSetting(notice)==AutomationLiveSetting.Polite&&UIElementAutomationPeer.CreatePeerForElement(notice).GetName().Contains("thresholds"));
            sample.Text="5";Click(ByName("Save preferences"));Check("valid preferences applied",Title()=="What the Port"&&((TextBlock)window.FindName("Status")).Text.Contains("DEMO"));
            CheckPlacement("return to list preserves bottom",bottom);
            Click(ByName("Select servers to stop (C)"));foreach(var check in All(Body()).OfType<CheckBox>().ToList()){if(check.IsChecked!=true){check.IsChecked=true;Click(check);}}
            Click(ByName("Stop selected server process trees"));Check("empty state after final cleanup offers listener discovery",Rows().Count()==0&&ByName("Include custom executables and other local apps").IsEnabled);
            var pin=(Button)window.FindName("Pin");Click(pin);Check("pin toggles",pin.Content.ToString()=="◆");
            Check("pin state has a meaningful accessible name",UIElementAutomationPeer.CreatePeerForElement(pin).GetName()=="Unpin panel");
            LocalizationTests();
            LaunchVisibilityTests();
            TrayLifetimeTests(args.Contains("--stress-tray") ? 100 : 3);
        }catch(Exception e){failed++;Console.WriteLine("FAIL UI exception: "+e);}
        finally{if(panel!=null)panel.Quit();else app.Shutdown();}
        Console.WriteLine("\n"+passed+" UI passed, "+failed+" failed");return failed==0?0:1;
    }
    const BindingFlags PrivateInstance=BindingFlags.NonPublic|BindingFlags.Instance;
    static void ForceStopTests(){
        var snapshot=(WhatThePort.Snapshot)Field("current");var server=snapshot.Servers.First();string name=server.Processes[0].Name;bool protect=server.Protected,allowed=server.CanForceStop;string scanError=snapshot.Error;int count=snapshot.Servers.Count;var config=(WhatThePort.Settings)Field("settings");int? font=config.FontScale;
        try{
            server.Protected=true;server.Processes[0].Name="redis-server";server.CanForceStop=true;config.FontScale=80;Click(Rows().First());
            Check("protected listener offers a separate manual force-stop action",All(Body()).OfType<Button>().Any(b=>AutomationProperties.GetName(b)=="Force stop protected listener"));
            Check("ordinary stop remains disabled for a manually stoppable listener",!ByName("Protected server").IsEnabled);
            snapshot.Error="Unavailable";Rerender();Check("scan failure disables manual force stop",!ByName("Force stop protected listener").IsEnabled);snapshot.Error=scanError;Rerender();
            window.Dispatcher.BeginInvoke(new Action(delegate{
                var dialog=window.OwnedWindows.Cast<Window>().Single(w=>w.Title=="Force stop");dialog.Opacity=0;
                try{
                    var input=All(dialog).OfType<TextBox>().Single();var confirm=All(dialog).OfType<Button>().Single(b=>AutomationProperties.GetName(b)=="Confirm force stop");
                    Check("force confirmation starts disabled with stable input identity",!confirm.IsEnabled&&AutomationProperties.GetAutomationId(input)=="force-port");
                    dialog.UpdateLayout();Check("small-font force controls retain a 30 DIP hit area",confirm.TransformToAncestor(dialog).TransformBounds(new Rect(new Point(),confirm.RenderSize)).Height>=29.5&&input.TransformToAncestor(dialog).TransformBounds(new Rect(new Point(),input.RenderSize)).Height>=29.5);
                    input.Text="wrong";Click(confirm);Check("wrong port cannot close the confirmation",dialog.IsVisible&&!confirm.IsEnabled);
                    input.Text=server.Port.ToString();Check("exact port enables explicit confirmation",confirm.IsEnabled);
                    Check("force dialog warns about data loss and retained children",All(dialog).OfType<TextBlock>().Any(t=>t.Text.Contains("database writes")&&t.Text.Contains("Child processes")));
                    CaptureVisual((FrameworkElement)dialog.Content,"force-stop-confirmation");
                    Click(All(dialog).OfType<Button>().Single(b=>AutomationProperties.GetName(b)=="Cancel force stop"));
                }finally{if(dialog.IsVisible)dialog.Close();}
            }));
            Click(ByName("Force stop protected listener"));Check("cancelling force stop preserves the server",snapshot.Servers.Count==count);
            config.FontScale=125;Rerender();
            window.Dispatcher.BeginInvoke(new Action(delegate{
                var dialog=window.OwnedWindows.Cast<Window>().Single(w=>w.Title=="Force stop");dialog.Opacity=0;
                try{dialog.UpdateLayout();var confirm=All(dialog).OfType<Button>().Single(b=>AutomationProperties.GetName(b)=="Confirm force stop");Check("large-font force dialog keeps its confirmation visible",confirm.TransformToAncestor(dialog).TransformBounds(new Rect(new Point(),confirm.RenderSize)).Bottom<=dialog.ActualHeight+1);All(dialog).OfType<TextBox>().Single().Text=server.Port.ToString();Click(confirm);}finally{if(dialog.IsVisible)dialog.Close();}
            }));
            Click(ByName("Force stop protected listener"));Check("confirmed demo force stop is simulated without native termination",snapshot.Servers.Count==count-1&&Message().Contains("No processes were stopped"));
            snapshot.Servers.Insert(0,server);server.CanForceStop=false;server.Processes[0].Name="WhatThePort";Rerender();Click(Rows().First());
            Check("critical server never offers the override",!ByName("Protected server").IsEnabled&&!All(Body()).OfType<Button>().Any(b=>AutomationProperties.GetName(b)=="Force stop protected listener"));
            var ko=new Strings("ko");Check("force confirmation has Korean labels",ko.T("Force stop")=="강제 종료"&&ko.F("Type port {0} to confirm",3000).Contains("3000")&&ko.T("Force stop protected listener")=="보호 리스너 강제 종료");
        }finally{if(!snapshot.Servers.Contains(server))snapshot.Servers.Insert(0,server);server.Protected=protect;server.Processes[0].Name=name;server.CanForceStop=allowed;snapshot.Error=scanError;config.FontScale=font;Invoke("Navigate","list");}
    }
    static double ChartVariation(Chart chart){
        double width=chart.Spark?38:360;chart.Height=chart.Spark?20:112;chart.Measure(new Size(width,chart.Height));chart.Arrange(new Rect(0,0,width,chart.Height));
        var visual=new DrawingVisual();using(var drawing=visual.RenderOpen())typeof(Chart).GetMethod("OnRender",PrivateInstance).Invoke(chart,new object[]{drawing});
        var line=visual.Drawing.Children.OfType<GeometryDrawing>().Single(d=>d.Pen!=null&&d.Geometry is StreamGeometry);
        return line.Geometry.GetRenderBounds(line.Pen).Height-line.Pen.Thickness;
    }
    static void ChartRangeTests(){
        var now=DateTime.UtcNow;
        foreach(bool spark in new[]{false,true})foreach(bool cpu in new[]{false,true}){
            var chart=new Chart{Spark=spark,Cpu=cpu,Threshold=spark?0:2*WhatThePort.Format.GB};
            foreach(int baseline in new[]{0,1,67,256})foreach(int change in new[]{0,1,2}){
                chart.Samples=Enumerable.Range(0,3).Select(i=>new WhatThePort.Sample{
                    At=now.AddSeconds(3*(i-2)),
                    Memory=(baseline+(i==1?change:0))*WhatThePort.Format.MB,
                    Cpu=baseline/10.0+(i==1?change/10.0:0)
                }).ToList();
                double variation=ChartVariation(chart);
                Check("[CHART] "+(spark?"list":"detail")+" "+(cpu?"CPU":"memory")+" series "+baseline+"+"+change+" has the expected movement",
                    change==0?Math.Abs(variation)<.01:variation>(spark?5:8));
            }
        }
        Invoke("Navigate","detail");var server=((WhatThePort.Snapshot)Field("current")).Servers.First();
        var previous=All(Body()).OfType<Chart>().First().Samples.Count;var sample=new WhatThePort.Sample{At=server.History.Last().At.AddSeconds(3),Memory=server.Memory+WhatThePort.Format.MB,Cpu=.2};
        server.History.Add(sample);server.Memory=sample.Memory;server.Cpu=sample.Cpu;Rerender();
        Check("visible charts receive the newest measurements after refresh",All(Body()).OfType<Chart>().All(c=>c.Samples.Count==previous+1&&c.Samples.Last()==sample));
        server.History.Remove(sample);server.Memory=server.History.Last().Memory;server.Cpu=server.History.Last().Cpu;Invoke("Navigate","list");
    }
    static Rect Displayed(FrameworkElement element){return element.TransformToAncestor(window).TransformBounds(new Rect(new Point(),element.RenderSize));}
    static void MotionTests(){
        var mode=typeof(WhatThePort.App.Panel).GetField("snapshotMode",PrivateInstance);
        try{
            mode.SetValue(panel,false);Invoke("Navigate","list");
            Check("navigation is immediately visible without animation",Body().Opacity==1&&!Body().HasAnimatedProperties&&Body().RenderTransform.Value.IsIdentity);
            Invoke("Navigate","detail");var server=((WhatThePort.Snapshot)Field("current")).Servers.First();
            var history=server.History;server.History=new List<WhatThePort.Sample>(history);var sample=new WhatThePort.Sample{At=server.History.Last().At.AddSeconds(3),Memory=server.Memory+50*WhatThePort.Format.MB,Cpu=20};server.History.Add(sample);Rerender();
            var chart=All(Body()).OfType<Chart>().First();
            Check("graph immediately shows new measurements without animation",chart.Samples.Last()==sample&&!chart.HasAnimatedProperties);
            server.History=history;
        }finally{mode.SetValue(panel,true);Invoke("Navigate","list");}
    }
    static void ResizeWindow(double width,double height){window.Width=width;window.Height=height;Layout();SendMessage(new WindowInteropHelper(window).Handle,0x0232,IntPtr.Zero,IntPtr.Zero);Pump();Layout();}
    static void ResponsiveSizingTests(){
        var original=PanelPlacement.PhysicalBounds(window);double originalWidth=window.Width,originalHeight=window.Height;
        double textHeight=Displayed(All(Rows().First()).OfType<TextBlock>().First(t=>t.Text=="menubar port monitor")).Height;
        var spark=All(Rows().First()).OfType<Chart>().Single();int samples=spark.Samples.Count;
        try{
            Check("header has no size step buttons",window.FindName("Smaller")==null&&window.FindName("Larger")==null);
            Check("window supports native resizing with safe minimum size",window.ResizeMode==ResizeMode.CanResize&&window.MinWidth==344&&window.MinHeight==460);
            var handle=new WindowInteropHelper(window).Handle;var bounds=PanelPlacement.PhysicalBounds(window);
            var points=new[]{new Point(bounds.Left+3,bounds.Top+3),new Point(bounds.Right-3,bounds.Top+3),new Point(bounds.Left+3,bounds.Bottom-3),new Point(bounds.Right-3,bounds.Bottom-3),new Point(bounds.Left+3,bounds.Top+bounds.Height/2),new Point(bounds.Right-3,bounds.Top+bounds.Height/2),new Point(bounds.Left+bounds.Width/2,bounds.Top+3),new Point(bounds.Left+bounds.Width/2,bounds.Bottom-3)};
            int[] hits={13,14,16,17,10,11,12,15};
            for(int i=0;i<points.Length;i++){int packed=(unchecked((ushort)(int)points[i].X))|(unchecked((ushort)(int)points[i].Y)<<16);Check("native resize hit target "+hits[i],SendMessage(handle,0x0084,IntPtr.Zero,new IntPtr(packed)).ToInt32()==hits[i]);}
            ResizeWindow(560,720);double wideSpark=Displayed(All(Rows().First()).OfType<Chart>().Single()).Width;
            CaptureVisual((FrameworkElement)window.Content,"list-large");
            ResizeWindow(344,460);var name=All(Rows().First()).OfType<TextBlock>().First(t=>t.Text=="menubar port monitor");spark=All(Rows().First()).OfType<Chart>().Single();
            Check("resizing keeps font ratio and measured samples",Near(Displayed(name).Height,textHeight)&&spark.Samples.Count==samples&&Displayed(spark).Width<wideSpark);
            var portLabel=All(Rows().First()).OfType<TextBlock>().First(t=>t.Text==":3000");
            Check("compact sparkline sits under its port without covering the project name",
                Displayed(spark).Top>=Displayed(portLabel).Bottom-1 && Displayed(spark).Right<=Displayed(name).Left);
            var idle=All(Rows().ElementAt(2)).OfType<TextBlock>().Single(t=>t.Text.Contains("no connections"));
            Check("compact list keeps the entire idle state beside the graph",
                idle.TextTrimming==TextTrimming.None&&Displayed(idle).Right<=window.ActualWidth&&
                Displayed(idle).Bottom<=Displayed(Rows().ElementAt(2)).Bottom);
            CaptureVisual((FrameworkElement)window.Content,"list-small");
            Click(ByName("Settings (Ctrl+,)"));var input=All(Body()).OfType<TextBox>().First();input.Text="unfinished";
            ResizeWindow(520,640);
            Check("resizing preserves incomplete form input",All(Body()).OfType<TextBox>().First()==input&&input.Text=="unfinished");
            var ratio=All(Body()).OfType<Slider>().Single(s=>(string)s.Tag=="font-scale");var before=PanelPlacement.PhysicalBounds(window);
            ratio.Value=125;Layout();Check("font percentage previews without resizing or replacing inputs",((ScaleTransform)Body().LayoutTransform).ScaleX==1.25&&PanelPlacement.PhysicalBounds(window)==before&&input.Text=="unfinished");
            CheckScaledPopup("large font");ratio.Value=80;Layout();
            Check("small form fields retain a 30 DIP hit area",All(Body()).OfType<TextBox>().All(t=>Displayed(t).Height>=29.5));
            Check("small settings switches and sliders retain a 30 DIP hit area",All(Body()).OfType<Control>().Where(c=>c is Slider||c is System.Windows.Controls.Primitives.ToggleButton).All(c=>Displayed(c).Height>=29.5));
            CheckScaledPopup("small font");ResizeWindow(344,460);ratio.Value=125;Layout();
            CaptureVisual((FrameworkElement)window.Content,"settings-small");
            var footer=(FrameworkElement)window.FindName("Footer");Check("small forms keep footer visible",Displayed(footer).Bottom<=window.ActualHeight&&Displayed(footer).Top>0);
            Click(ByName("Discard changes"));Check("cancel restores saved font percentage",((ScaleTransform)Body().LayoutTransform).ScaleX==1);
            Click(ByName("Settings (Ctrl+,)"));All(Body()).OfType<Slider>().Single(s=>(string)s.Tag=="font-scale").Value=125;Click(ByName("Save preferences"));
            Check("save keeps selected font percentage",((ScaleTransform)Body().LayoutTransform).ScaleX==1.25);
            Invoke("Navigate","detail");var port=All(Body()).OfType<TextBlock>().Single(t=>t.Text==":"+((WhatThePort.Snapshot)Field("current")).Servers.First().Port);var run=All(Body()).OfType<TextBlock>().Single(t=>t.Text.StartsWith("Running for "));
            Check("[COMPACT] small detail keeps port and runtime on separate lines",Displayed(run).Top>=Displayed(port).Bottom-1&&Displayed(port).Right<=window.ActualWidth);
            var openLabel=(TextBlock)ByName("Open local server (O)").Content;Check("[DIGITS] small open action keeps port digits together",openLabel.Text.Contains("\n:")&&openLabel.TextWrapping==TextWrapping.NoWrap&&Displayed(openLabel).Right<=window.ActualWidth);
            CaptureVisual((FrameworkElement)window.Content,"detail-small");Invoke("Navigate","list");
            Click(ByName("Settings (Ctrl+,)"));All(Body()).OfType<Slider>().Single(s=>(string)s.Tag=="font-scale").Value=100;Click(ByName("Save preferences"));
            var resized=PanelPlacement.PhysicalBounds(window);window.Hide();window.Show();Invoke("Place",true,false);Layout();Check("reopening keeps freely resized dimensions",Near(PanelPlacement.PhysicalBounds(window).Width,resized.Width)&&Near(PanelPlacement.PhysicalBounds(window).Height,resized.Height));
        }finally{
            Invoke("Navigate","list");ResizeWindow(originalWidth,originalHeight);PanelPlacement.Place(window,originalHeight,new Point(original.Left,original.Bottom),true,false,originalWidth);Layout();Invoke("RememberPosition");
        }
    }
    static void CleanupReviewTests(){
        var settings=(WhatThePort.Settings)Field("settings");
        double width=window.Width,height=window.Height;int? font=settings.FontScale;
        try{
            settings.FontScale=125;ResizeWindow(344,460);Rerender();
            Click(ByName("Select servers to stop (C)"));
            var footer=(StackPanel)window.FindName("Footer");
            var scroll=(ScrollViewer)window.FindName("Scroll");
            Func<string,bool> visible=word=>All(footer).OfType<TextBlock>().Any(t=>
                t.Text.Contains(word) && t.IsVisible && Displayed(t).Top>=Displayed(footer).Top-1 &&
                Displayed(t).Bottom<=Displayed(ByName("Stop selected server process trees")).Top+1);
            Check("[REVIEW] selected ports, names and immediate stop warning stay above the action at 344x460 and 125%",
                visible(":5173") && visible("feat/export svg") && visible(":8000") && visible("fix/auth timeout") &&
                visible("immediately") && !visible(":3000") && scroll.ActualHeight>=56 &&
                Displayed(ByName("Stop selected server process trees")).Bottom<=window.ActualHeight);
            CaptureVisual((FrameworkElement)window.Content,"cleanup-review-small");
            var selected=All(Body()).OfType<CheckBox>().First(c=>c.IsChecked==true);
            selected.IsChecked=false;Click(selected);
            scroll.ScrollToEnd();Layout();
            Check("deselecting removes only that target from the fixed review",
                !visible(":5173") && visible(":8000") && visible("immediately"));
            foreach(var box in All(Body()).OfType<CheckBox>().Where(c=>c.IsChecked!=true).ToList()){
                box.IsChecked=true;Click(box);
            }
            var review=footer.Children.OfType<ScrollViewer>().Single();
            review.ScrollToEnd();Layout();Pump();
            Rerender();
            var updated=footer.Children.OfType<ScrollViewer>().Single();
            Check("reviewing many targets retains the scroll offset and visible warning after refresh",
                updated.VerticalOffset>0 && visible("immediately") && scroll.ActualHeight>=56);
            CaptureVisual((FrameworkElement)window.Content,"cleanup-review-many");
            Click(ByName("Cancel cleanup"));
        }finally{settings.FontScale=font;ResizeWindow(width,height);Invoke("Navigate","list");}
    }
    static void SnoozePreferenceTests(){
        const string action="Pause or resume resource notifications";
        Click(ByName("Settings (Ctrl+,)"));Click(ByName(action));
        ChooseLanguage("한국어");ChooseLanguage("English");
        Click(ByName("Discard changes"));Click(ByName("Settings (Ctrl+,)"));
        bool discarded=ByName(action).Content.ToString()=="Snooze alerts for 1 hour";
        Check("[PAUSECANCEL] discarding a language preview also discards a pending alert pause",discarded);
        if(!discarded)Click(ByName(action));
        Click(ByName(action));
        InputField("SAMPLE INTERVAL · seconds (1–30)").Text="0";Click(ByName("Save preferences"));
        Check("failed save does not pause running notifications",(DateTime)Field("snoozeUntil")<=DateTime.UtcNow);
        InputField("SAMPLE INTERVAL · seconds (1–30)").Text="3";Click(ByName("Save preferences"));
        Click(ByName("Settings (Ctrl+,)"));
        var expiry=(DateTime)Field("snoozeUntil");
        Check("saving starts a one-hour pause and exposes the expiry",
            expiry>DateTime.UtcNow.AddMinutes(59) && ByName(action).Content.ToString().Contains(expiry.ToLocalTime().ToString("HH:mm")));
        Click(ByName(action));Press(Key.Escape);Click(ByName("Settings (Ctrl+,)"));
        Check("Escape keeps the exact previous pause deadline",(DateTime)Field("snoozeUntil")==expiry);
        if((DateTime)Field("snoozeUntil")>DateTime.UtcNow)Click(ByName(action));
        Click(ByName("Save preferences"));
        Check("saving resume restores alerts",(DateTime)Field("snoozeUntil")<=DateTime.UtcNow);
        Click(ByName("Settings (Ctrl+,)"));Click(ByName(action));
        ChooseLanguage("한국어");
        Check("the pause preview survives language changes without changing live alerts",
            ByName("리소스 알림 일시 중지 또는 재개").Content.ToString().Contains("저장 시") && (DateTime)Field("snoozeUntil")<=DateTime.UtcNow);
        ChooseLanguage("English");
        Invoke("ToggleSnooze");Click(ByName("Discard changes"));
        Check("a tray pause takes effect immediately and survives discarding preferences",(DateTime)Field("snoozeUntil")>DateTime.UtcNow);
        Invoke("ToggleSnooze");
    }
    static void EmptyStateTests(){
        var snapshot=(WhatThePort.Snapshot)Field("current");var settings=(WhatThePort.Settings)Field("settings");double width=window.Width,height=window.Height;int? font=settings.FontScale;
        try{
            var empty=new WhatThePort.Snapshot{TotalMemory=snapshot.TotalMemory,FreeMemory=snapshot.FreeMemory};typeof(WhatThePort.App.Panel).GetField("current",PrivateInstance).SetValue(panel,empty);settings.FontScale=125;ResizeWindow(344,460);Rerender();
            var state=All(Body()).OfType<StackPanel>().Single(p=>(string)p.Tag=="empty-state");
            Check("[FILTER] filtered empty state does not claim no development servers exist",All(state).OfType<TextBlock>().Any(t=>t.Text=="No servers match this filter"));
            Check("[EMPTY] empty state wraps without decorative glyph or active cleanup",All(state).OfType<TextBlock>().All(t=>t.Text!=":_"&&t.TextWrapping==TextWrapping.Wrap)&&!ByName("Select servers to stop (C)").IsEnabled&&Displayed(state).Right<=window.ActualWidth);
            Check("empty discovery action fits above the footer at minimum size and maximum font",Displayed(ByName("Include custom executables and other local apps")).Bottom<=Displayed((FrameworkElement)window.FindName("Footer")).Top);
            ByName("Settings (Ctrl+,)").Focus();Press(Key.C);
            Check("[CLEANKEY] C respects disabled cleanup on an empty list",Title()=="What the Port");
            if(Title()=="Clean up")Press(Key.Escape);
            CaptureVisual((FrameworkElement)window.Content,"empty-small");Click(ByName("Include custom executables and other local apps"));
            Check("all-listeners empty state hides redundant discovery action",settings.AllListeners&&All(Body()).OfType<TextBlock>().Any(t=>t.Text=="No listening ports")&&!All(Body()).OfType<Button>().Any(b=>AutomationProperties.GetName(b)=="Include custom executables and other local apps"));
            empty.Error="Test scan failure";Rerender();Check("[SCANERROR] scan failure is distinct from a normal empty list",All(Body()).OfType<TextBlock>().Any(t=>t.Text=="Scan unavailable")&&!All(Body()).OfType<TextBlock>().Any(t=>t.Text=="No listening ports"));
            ByName("Settings (Ctrl+,)").Focus();Press(Key.C);
            Check("C cannot open cleanup after a failed scan",Title()=="What the Port");
        }finally{settings.AllListeners=false;settings.FontScale=font;typeof(WhatThePort.App.Panel).GetField("current",PrivateInstance).SetValue(panel,snapshot);ResizeWindow(width,height);Invoke("Navigate","list");}
    }
    static void CheckScaledPopup(string size){
        var select=All(Body()).OfType<ComboBox>().First();select.IsDropDownOpen=true;Layout();Pump();
        try{
            var popup=(System.Windows.Controls.Primitives.Popup)select.Template.FindName("PART_Popup",select);var child=(FrameworkElement)popup.Child;child.UpdateLayout();
            double popupWidth=child.PointToScreen(new Point(child.ActualWidth,0)).X-child.PointToScreen(new Point()).X;
            double selectWidth=select.PointToScreen(new Point(select.ActualWidth,0)).X-select.PointToScreen(new Point()).X;
            if(Math.Abs(popupWidth-selectWidth)>2)Console.WriteLine("INFO "+size+" dropdown="+popupWidth+" field="+selectWidth+" child="+child.ActualWidth);
            Check(size+" dropdown matches scaled field width",popup.IsOpen&&Math.Abs(popupWidth-selectWidth)<=2);
        }finally{select.IsDropDownOpen=false;Pump();}
    }
    static void NavigationLayoutTests(){
        var snapshot=(WhatThePort.Snapshot)Field("current");
        var extras=Demo.Create().Servers;
        foreach(var server in extras)server.Key+="-scroll";
        snapshot.Servers.AddRange(extras);
        Rerender();
        Invoke("Place",false,false);Layout();
        Rect initial=PanelPlacement.PhysicalBounds(window);
        var summary=(StackPanel)window.FindName("Summary");var summaryAt=summary.TranslatePoint(new Point(),window);
        var scroll=(ScrollViewer)window.FindName("Scroll");scroll.ScrollToBottom();Layout();
        Check("memory and CPU summary stay fixed while server rows scroll",summary.TranslatePoint(new Point(),window)==summaryAt&&scroll.VerticalOffset>0);
        Check("server rows have no redundant hover tooltips",Rows().All(r=>r.ToolTip==null&&All(r).OfType<FrameworkElement>().All(e=>e.ToolTip==null)));
        Click(Rows().First());
        Check("[SCROLL] server detail opens at the top after scrolling the list",Near(scroll.VerticalOffset,0));
        Check("detail keeps list size and position",PanelPlacement.PhysicalBounds(window)==initial);
        var expander=All(Body()).OfType<Expander>().Single();
        var chart=All(Body()).OfType<Chart>().First();
        Check("process details appear beside project information before charts",expander.TranslatePoint(new Point(),Body()).Y<chart.TranslatePoint(new Point(),Body()).Y);
        scroll.ScrollToBottom();Layout();Click(ByName("Manage project links and copy local URL"));
        Check("project links open at the top after scrolling detail",Near(scroll.VerticalOffset,0));
        Check("links keep list size and position",PanelPlacement.PhysicalBounds(window)==initial);
        Click((Button)window.FindName("Back"));
        Check("[BACK] links Back returns to the originating detail",Title()=="menubar port monitor");
        Invoke("Navigate","list");Click(ByName("Settings (Ctrl+,)"));
        Check("settings keep list size and position",PanelPlacement.PhysicalBounds(window)==initial);
        var inputs=All(Body()).OfType<TextBox>().Take(4).ToArray();
        var a=inputs[0].TranslatePoint(new Point(),Body());var second=inputs[1].TranslatePoint(new Point(),Body());
        var c=inputs[2].TranslatePoint(new Point(),Body());var d=inputs[3].TranslatePoint(new Point(),Body());
        Check("numeric settings use two equal-width fields per row",Near(a.Y,second.Y)&&second.X>a.X&&Near(c.Y,d.Y)&&c.Y>a.Y&&Near(inputs[0].ActualWidth,inputs[1].ActualWidth));
        Check("settings offer Windows login startup toggle",All(Body()).OfType<System.Windows.Controls.Primitives.ToggleButton>().Any(t=>(string)t.Tag=="startup"));
        inputs[0].Text="9";
        var startup=All(Body()).OfType<System.Windows.Controls.Primitives.ToggleButton>().Single(t=>(string)t.Tag=="startup");startup.IsChecked=true;
        var opacity=All(Body()).OfType<Slider>().Single(s=>(string)s.Tag=="opacity");opacity.Value=60;Layout();
        Check("opacity preview affects only background",Near(((Border)window.FindName("PanelBackground")).Background.Opacity,.6)&&Near(window.Opacity,0)&&Near(inputs[0].Opacity,1));
        Invoke("ToggleSnooze");
        Check("snooze button exposes resume and expiry without losing draft input",(DateTime)Field("snoozeUntil")>DateTime.UtcNow&&Message().Contains("snoozed")&&inputs[0].Text=="9"&&ByName("Pause or resume resource notifications").Content.ToString().Contains("Resume alerts")&&ByName("Pause or resume resource notifications").Content.ToString().Contains(((DateTime)Field("snoozeUntil")).ToLocalTime().ToString("HH:mm")));
        Invoke("ToggleSnooze");Check("[SNOOZE] snooze toggles off immediately",(DateTime)Field("snoozeUntil")<DateTime.UtcNow&&Message().Contains("resumed")&&ByName("Pause or resume resource notifications").Content.ToString()=="Snooze alerts for 1 hour");
        Click(ByName("Discard changes"));Click(ByName("Settings (Ctrl+,)"));
        Check("cancel discards startup and opacity previews",All(Body()).OfType<System.Windows.Controls.Primitives.ToggleButton>().Single(t=>(string)t.Tag=="startup").IsChecked==false&&Near(((Border)window.FindName("PanelBackground")).Background.Opacity,1));
        Invoke("Navigate","list");
        double initialWidth=window.Width,initialHeight=window.Height;ResizeWindow(500,660);var larger=PanelPlacement.PhysicalBounds(window);
        Check("edge resize enlarges the panel",larger.Width>initial.Width&&larger.Height>=initial.Height);
        Click(Rows().First());Check("navigation preserves user-selected size",PanelPlacement.PhysicalBounds(window)==larger);
        Click(ByName("Manage project links and copy local URL"));Press(Key.Escape);Check("[ESCAPE] links Escape returns to server detail",Title()=="menubar port monitor");
        Invoke("Navigate","list");ResizeWindow(initialWidth,initialHeight);PanelPlacement.Place(window,initialHeight,new Point(initial.Left,initial.Bottom),true,false,initialWidth);Layout();Invoke("RememberPosition");
        Rows().First().Focus();scroll.ScrollToBottom();Layout();double offset=scroll.VerticalOffset;Rerender();Check("[SCROLLKEEP] refresh preserves scroll even when the focused row is outside the viewport",offset>0&&Near(scroll.VerticalOffset,offset));
        foreach(var server in extras)snapshot.Servers.Remove(server);
        Rerender();
        typeof(WhatThePort.App.Panel).GetField("stopDetails",PrivateInstance).SetValue(panel,"Test server stopped.");
        var dialog=(Window)typeof(WhatThePort.App.Panel).GetMethod("StopDetailsWindow",PrivateInstance).Invoke(panel,null);
        try{var text=All(dialog).OfType<TextBox>().Single();Check("stop result window uses app theme and offers close",text.IsReadOnly&&((SolidColorBrush)text.Background).Color==Color.FromRgb(16,24,32)&&All(dialog).OfType<Button>().Any(b=>AutomationProperties.GetName(b)=="Close"));dialog.Opacity=0;dialog.Show();dialog.UpdateLayout();CaptureVisual((FrameworkElement)dialog.Content,"stop-result");}finally{dialog.Close();}
        typeof(WhatThePort.App.Panel).GetField("stopDetails",PrivateInstance).SetValue(panel,null);
    }
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr owner,int message,IntPtr wparam,IntPtr lparam);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr owner,int message,IntPtr wparam,IntPtr lparam);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int RegisterWindowMessage(string name);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr handle);
    static void ProcessDetailsLoadingTests(){
        var server=((WhatThePort.Snapshot)Field("current")).Servers[0];var original=server.Processes;
        try{
            server.Processes=Enumerable.Range(0,500).Select(i=>new WhatThePort.ProcessNode{Pid=100000+i,Name="worker-"+i,Started=server.Started,Memory=WhatThePort.Format.MB,Depth=1}).ToList();
            typeof(WhatThePort.App.Panel).GetField("processesExpanded",PrivateInstance).SetValue(panel,false);Rerender();
            var processes=All(Body()).OfType<Expander>().Single();
            Check("collapsed process details defer row creation",((StackPanel)processes.Content).Children.Count==0);
            var watch=System.Diagnostics.Stopwatch.StartNew();for(int i=0;i<10;i++)Rerender();watch.Stop();
            processes=All(Body()).OfType<Expander>().Single();
            Console.WriteLine("PERF collapsed detail: 500 processes; 10 refreshes; "+watch.ElapsedMilliseconds+" ms; child rows="+((StackPanel)processes.Content).Children.Count);
            processes.IsExpanded=true;Layout();
            Check("expanding process details loads every current row",((StackPanel)processes.Content).Children.Count==500&&All(processes).OfType<TextBlock>().Any(t=>t.Text.Contains("worker-499")));
            server.Processes=new List<WhatThePort.ProcessNode>{new WhatThePort.ProcessNode{Pid=199999,Name="replacement-worker",Started=server.Started}};Rerender();
            processes=All(Body()).OfType<Expander>().Single();
            Check("expanded process refresh preserves expansion and current data",processes.IsExpanded&&((StackPanel)processes.Content).Children.Count==1&&All(processes).OfType<TextBlock>().Any(t=>t.Text.Contains("replacement-worker")));
            processes.IsExpanded=false;Rerender();processes=All(Body()).OfType<Expander>().Single();
            Check("collapsed process refresh stops constructing child rows",!processes.IsExpanded&&((StackPanel)processes.Content).Children.Count==0);
        }finally{server.Processes=original;typeof(WhatThePort.App.Panel).GetField("processesExpanded",PrivateInstance).SetValue(panel,false);Rerender();}
    }
    static object Field(string name){return typeof(WhatThePort.App.Panel).GetField(name,PrivateInstance).GetValue(panel);}
    static void Invoke(string name,params object[] args){typeof(WhatThePort.App.Panel).GetMethod(name,PrivateInstance).Invoke(panel,args);}
    static void TrayEvent(IntPtr owner,int code){SendMessage(owner,0x8002,IntPtr.Zero,new IntPtr((1<<16)|code));Pump();}
    static void TrayLifetimeTests(int cycles){
        // Isolated storage and startup registration.
        typeof(WhatThePort.App.Panel).GetField("closing",PrivateInstance).SetValue(panel,true);
        ((TrayIcon)Field("tray")).Dispose();((HwndSource)Field("notificationWindow")).Dispose();window.Close();
        string storage=Path.Combine(Path.GetTempPath(),"wtp-ui-"+Guid.NewGuid().ToString("N"));
        try{
            new WhatThePort.Store(storage).SaveSettings(new WhatThePort.Settings{Notifications=false,Cleanup="Off"});
            panel=new WhatThePort.App.Panel(false,false,storage,"en",Path.Combine(storage,"startup"),StartupRegistry(storage));window=null;
            var tray=(TrayIcon)Field("tray");var owner=(IntPtr)Field("handle");
            Check("background startup creates tray without a WPF panel",panel.Window==null&&tray.Visible&&IsWindow(owner));
            SendMessage(owner,0x8002,IntPtr.Zero,new IntPtr((2<<16)|0x400));
            Check("unrelated tray icon callbacks are ignored",panel.Window==null);
            SendMessage(owner,0x8002,IntPtr.Zero,new IntPtr((1<<16)|0x400));window=panel.Window;window.Opacity=0;Layout();
            Check("native tray click opens the deferred panel",panel.IsVisible&&Title()=="What the Port");
            Check("live footer leaves room for actions",((TextBlock)window.FindName("Status")).Visibility==Visibility.Collapsed);
            SendMessage(owner,0x0312,new IntPtr(1),IntPtr.Zero);Pump();Check("hotkey hides the visible panel while tray stays active",!panel.IsVisible&&tray.Visible);
            SendMessage(owner,0x0312,new IntPtr(1),IntPtr.Zero);Layout();
            Click((Button)window.FindName("Pin"));
            typeof(WhatThePort.App.Panel).GetField("current",PrivateInstance).SetValue(panel,Demo.Create());Rerender();
            Click(Rows().First());
            Check("unregistered session and preview share one link management button",!All(window).OfType<Button>().Any(b=>AutomationProperties.GetName(b)=="Resume linked agent session (A)"||AutomationProperties.GetName(b)=="Open Vercel preview (V)")&&All(window).OfType<Button>().Count(b=>AutomationProperties.GetName(b)=="Manage project links and copy local URL")==1);
            Invoke("Navigate","list");
            Click(Rows().First());var chart=All(Body()).OfType<Chart>().First();chart.Focus();Press(Key.Home);var selectedTime=chart.SelectedTime;
            string detailTitle=Title();TrayEvent(owner,0x401);
            Check("native tray keyboard activation hides panel and releases chart controls",!panel.IsVisible&&Body().Children.Count==0);
            Invoke("SuspendWindow");Check("idle release closes only the panel and retains the tray",panel.Window==null&&tray.Visible&&IsWindow(owner));
            TrayEvent(owner,0x400);window=panel.Window;window.Opacity=0;Layout();
            Check("reopening restores detail and pin state",Title()==detailTitle&&((Button)window.FindName("Pin")).Content.ToString()=="◆");
            Check("reopening restores chart selection",All(Body()).OfType<Chart>().First().SelectedTime==selectedTime);
            var closedWindows=cycles>3?new List<WeakReference>():null;
            var elapsed=System.Diagnostics.Stopwatch.StartNew();
            for(int i=0;i<cycles;i++){
                if(closedWindows!=null)closedWindows.Add(new WeakReference(window));
                window.Hide();Invoke("SuspendWindow");SendMessage(owner,0x0312,new IntPtr(1),IntPtr.Zero);window=panel.Window;window.Opacity=0;Layout();
                Check("hotkey reopens released panel "+(i+1),panel.IsVisible&&Title()==detailTitle&&tray.Visible);
                if(closedWindows!=null&&(i+1)%25==0){
                    Pump();GC.Collect();GC.WaitForPendingFinalizers();Pump();GC.Collect();
                    Console.WriteLine("INFO tray cycles={0} elapsedMs={1} retainedWindows={2}",i+1,elapsed.ElapsedMilliseconds,closedWindows.Count(w=>w.IsAlive));
                }
            }
            if(closedWindows!=null)Check("previous batches of closed panels are collectible",!closedWindows.Take(cycles-25).Any(w=>w.IsAlive));
            Click((Button)window.FindName("Back"));Click(ByName("Settings (Ctrl+,)"));
            var input=All(Body()).OfType<TextBox>().First();input.Text="17";window.Hide();Invoke("SuspendWindow");
            Check("idle release preserves unsaved settings",panel.Window==window&&input.Text=="17");
            TrayEvent(owner,0x405);Check("notification click reveals unsaved settings",panel.IsVisible&&Title()=="Settings"&&input.Text=="17");
            Click((Button)window.FindName("Back"));Click(Rows().First());Click(ByName("Manage project links and copy local URL"));
            input=All(Body()).OfType<TextBox>().First();input.Text="unsaved-link";window.Hide();Invoke("SuspendWindow");
            Check("idle release preserves unsaved project links",panel.Window==window&&input.Text=="unsaved-link");
            panel.ShowFromLaunch();Layout();Click((Button)window.FindName("Back"));window.Hide();Invoke("SuspendWindow");
            SendMessage(owner,RegisterWindowMessage("TaskbarCreated"),IntPtr.Zero,IntPtr.Zero);
            Check("tray survives Explorer recovery notification while UI is released",tray.Visible&&panel.Window==null);
            // Dismiss only this test-owned popup; never synthesize global mouse/keyboard input.
            using(var dismiss=new System.Threading.Timer(delegate{PostMessage(owner,0x001F,IntPtr.Zero,IntPtr.Zero);},null,250,250)){
                SendMessage(owner,0x8002,new IntPtr(-1),new IntPtr((1<<16)|0x7B));
            }
            Check("native tray context menu opens and dismisses without creating panel",tray.Visible&&panel.Window==null);
            panel.ShowFromLaunch();window=panel.Window;window.Opacity=0;Layout();
            Check("explicit activation still works after release",panel.IsVisible);
            LanguagePreviewTests(storage);
            DecimalFlow(storage);
            NotificationModeFlow(storage);
            RefreshDuringSave();
            SelectionFlow(storage);
            tray.Dispose();tray.Dispose();Check("tray disposal is idempotent",!tray.Visible);
        }finally{Registry.CurrentUser.DeleteSubKey(StartupRegistry(storage),false);if(Directory.Exists(storage))Directory.Delete(storage,true);}
    }
    static TextBox InputField(string label){
        return All(Body()).OfType<TextBox>().Single(t=>(string)t.Tag=="input-"+label);
    }
    static void NotificationModeFlow(string storage){
        string path=Path.Combine(storage,"settings.json"),original=File.ReadAllText(path);
        Func<CheckBox> notifications=()=>All(Body()).OfType<CheckBox>().Single(c=>(string)c.Tag=="check-Desktop notifications");
        Func<ComboBox> cleanup=()=>All(Body()).OfType<ComboBox>().Single(c=>(string)c.Tag=="select-AUTOMATIC CLEAN UP");
        Click(ByName("Settings (Ctrl+,)"));
        notifications().IsChecked=false;cleanup().SelectedItem="Ask";Click(ByName("Save preferences"));
        Check("[ASKALERT] Ask requires desktop notifications before saving",
            Title()=="Settings" && File.ReadAllText(path)==original && Message().Contains("notifications") && cleanup().SelectedItem.ToString()=="Ask");
        if(Title()!="Settings")Click(ByName("Settings (Ctrl+,)"));
        CaptureVisual((FrameworkElement)window.Content,"settings-notifications-required");
        notifications().IsChecked=true;
        Check("enabling notifications clears the conflict immediately",String.IsNullOrEmpty(Message()));
        Click(ByName("Save preferences"));
        var store=new WhatThePort.Store(storage);
        Check("enabling notifications allows Ask to be saved",store.LoadSettings().Notifications && store.LoadSettings().Cleanup=="Ask");
        Click(ByName("Settings (Ctrl+,)"));
        cleanup().SelectedItem="Off";notifications().IsChecked=false;Click(ByName("Save preferences"));
        Check("Off still works without desktop notifications",!store.LoadSettings().Notifications && store.LoadSettings().Cleanup=="Off");
    }
    static void DecimalFlow(string storage){
        const string memory="MEMORY ALERT · GB", idle="IDLE THRESHOLD · hours (0.05–720)";
        var store=new WhatThePort.Store(storage);
        Click(ByName("Settings (Ctrl+,)"));
        InputField(memory).Text="1,5";InputField(idle).Text="0,5";
        Click(ByName("Save preferences"));
        var saved=store.LoadSettings();
        Check("[DECIMAL] comma decimals persist in GB and hours",saved.MemoryGB==1.5 && saved.IdleHours==.5);
        Click(ByName("Settings (Ctrl+,)"));
        InputField(memory).Text="1,2.5";
        Click(ByName("Save preferences"));
        Check("[MIXED] mixed separators keep the draft and previous settings",
            Title()=="Settings" && InputField(memory).Text=="1,2.5" && store.LoadSettings().MemoryGB==saved.MemoryGB);
        if(Title()!="Settings")Click(ByName("Settings (Ctrl+,)"));
        InputField(memory).Text="2.0";InputField(idle).Text="4.0";
        Click(ByName("Save preferences"));
        saved=store.LoadSettings();
        Check("dot decimals persist in GB and hours",saved.MemoryGB==2 && saved.IdleHours==4);
    }
    static void ProjectLinkWorkflow(string storage,string key,Action changePort,Action refresh,Action stopListener){
        Action openServer=delegate{
            Invoke("Navigate","list");
            Click(Rows().Single(row=>(string)row.Tag=="server-"+key));
        };
        openServer();
        Click(ByName("Manage project links and copy local URL"));
        var inputs=All(Body()).OfType<TextBox>().ToList();
        inputs[0].Text=storage+"/";
        inputs[1].Text="session-42";
        Click(ByName("Save project links"));
        Check("[SLASH] a saved session with a trailing slash is available from detail",
            All(Body()).OfType<TextBlock>().Any(t=>t.Text.Contains("session-42")));

        string file=Path.Combine(storage,"links.json");
        string originalLinks=File.ReadAllText(file);
        Click(ByName("Manage project links and copy local URL"));
        InputField("VERCEL PREVIEW URL").Text="https://app.vercel.app/?x-vercel-protection-bypass=sample-value";
        Click(ByName("Save project links"));
        Check("a credential in a preview URL leaves the saved session intact and the form editable",
            Title()=="Project links" && File.ReadAllText(file)==originalLinks && InputField("SESSION ID").Text=="session-42" &&
            !String.IsNullOrEmpty(Message()) && !Message().Contains("sample-value"));
        InputField("VERCEL PREVIEW URL").Text="";
        Click(ByName("Save project links"));
        foreach(bool refreshFirst in new[]{true,false}){
            Click(ByName("Manage project links and copy local URL"));
            string before=File.ReadAllText(file);
            InputField("SESSION ID").Text="draft-session";
            changePort();
            if(refreshFirst)refresh();
            Click(ByName("Save project links"));
            Check((refreshFirst?"[LINKPORT] after":"[LIVEPORT] before")+" refresh a port change preserves saved links and the draft",
                File.ReadAllText(file)==before && Title()=="Project links" &&
                InputField("SESSION ID").Text=="draft-session" && !String.IsNullOrEmpty(Message()));
            if(!refreshFirst)refresh();
            openServer();
        }
        Click(ByName("Manage project links and copy local URL"));
        InputField("SESSION ID").Text="new-port-session";
        Click(ByName("Save project links"));
        var saved=new WhatThePort.Store(storage).LoadLinks();
        Check("reopening on the current port saves independently of the original session",
            saved.Count==2 && saved.Any(l=>l.Session=="session-42") && saved.Any(l=>l.Session=="new-port-session"));
        string validLinks=File.ReadAllText(file);
        File.WriteAllText(file,"{broken");
        openServer();
        Func<bool> warning=()=>All(Body()).OfType<TextBlock>().Any(t=>t.IsVisible && t.Text.Contains("links.json"));
        bool warnedOnDetail=warning() && !All(Body()).OfType<TextBlock>().Any(t=>t.Text=="Not linked");
        CaptureVisual((FrameworkElement)window.Content,"link-read-error-detail");
        Click(ByName("Manage project links and copy local URL"));
        Check("[LINKREAD] unreadable links are identified before editing and saving is disabled",
            warnedOnDetail && warning() && !ByName("Save project links").IsEnabled && File.ReadAllText(file)=="{broken");
        CaptureVisual((FrameworkElement)window.Content,"link-read-error-editor");
        File.WriteAllText(file,validLinks);
        Click(ByName("Back to server"));
        Click(ByName("Manage project links and copy local URL"));
        Check("reopening repaired links clears the warning and restores the session",
            !warning() && ByName("Save project links").IsEnabled && InputField("SESSION ID").Text=="new-port-session");
        Click(ByName("Back to server"));
        var links=Enumerable.Range(1,20).Select(port=>new WhatThePort.ProjectLink {
            Port=port, Folder=storage, Preview="https://test.vercel.app/"+new string('a',51000)
        }).ToList();
        links.Add(new WhatThePort.ProjectLink{Port=21,Folder=storage,Preview="https://test.vercel.app/"});
        int remaining=1024*1024-40-System.Text.Encoding.UTF8.GetByteCount(WhatThePort.Store.Json(links));
        links.Last().Preview+=new string('b',remaining);
        string original=WhatThePort.Store.Json(links);
        File.WriteAllText(file,original);
        Click(ByName("Manage project links and copy local URL"));
        All(Body()).OfType<TextBox>().ElementAt(1).Text="retry-this";
        Click(ByName("Save project links"));
        Check("[LIMIT] a full link file preserves earlier sessions and keeps the edit open",
            File.ReadAllText(file)==original && Title()=="Project links" && Message().Contains("limit") &&
            All(Body()).OfType<TextBox>().Any(t=>t.Text=="retry-this"));
        File.WriteAllText(file,validLinks);
        stopListener();
        refresh();
        Click(ByName("Save project links"));
        Check("a stopped listener cannot replace an existing project link",
            File.ReadAllText(file)==validLinks && Title()=="Project links" && InputField("SESSION ID").Text=="retry-this" &&
            Message().Contains("stopped"));
        Invoke("Navigate","list");
    }
    static void WaitForUi(Func<bool> ready){
        var clock=System.Diagnostics.Stopwatch.StartNew();
        while(!ready()){
            if(clock.ElapsedMilliseconds>10000)throw new TimeoutException("Server list did not update.");
            Pump();Thread.Sleep(10);
        }
        Layout();
    }
    static void SelectionFlow(string storage){
        string fixture=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"wtp-tests.exe");
        var start=new System.Diagnostics.ProcessStartInfo(fixture,"--changing-listener"){
            WorkingDirectory=storage,UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true
        };
        using(var owned=System.Diagnostics.Process.Start(start)){
            try{
                string key=owned.Id+":"+owned.StartTime.ToUniversalTime().Ticks;
                Func<int> readPort=delegate{
                    var line=owned.StandardOutput.ReadLineAsync();
                    if(!line.Wait(5000))throw new TimeoutException("Fixture listener did not start.");
                    return Int32.Parse(line.Result);
                };
                Func<CheckBox> target=()=>All(Body()).OfType<CheckBox>().Single(c=>(string)c.Tag=="select-"+key);
                Func<WhatThePort.Server> server=()=>((WhatThePort.Snapshot)Field("current")).Servers.Single(s=>s.Key==key);
                Action refresh=delegate{
                    System.Threading.Tasks.Task scan=null;
                    window.Dispatcher.BeginInvoke(new Action(delegate{scan=panel.Refresh();}));
                    WaitForUi(()=>scan!=null && scan.IsCompleted);
                    scan.GetAwaiter().GetResult();
                };
                int port=readPort();
                refresh();
                if(server().Port!=port)throw new InvalidOperationException("Fixture identity mismatch.");
                Click(ByName("Select servers to stop (C)"));
                target().IsChecked=true;Click(target());
                if(target().IsChecked!=true)throw new InvalidOperationException("Fixture was not selected.");
                owned.StandardInput.WriteLine("change");
                int changed=readPort();
                refresh();
                if(server().Port!=changed || target().IsChecked!=false)
                    throw new InvalidOperationException("FAIL [SELECT] refresh retained a selection after a port change.");
                Check("[SELECT] refresh clears a changed listener",changed!=port);
                target().IsChecked=true;Click(target());
                var selection=(HashSet<string>)Field("selected");
                var tree=server().Processes;
                if(owned.HasExited || !selection.SetEquals(new[]{key}) || tree.Count!=1 || tree[0].Identity!=key)
                    throw new InvalidOperationException("Only the owned test listener may be selected.");
                owned.StandardInput.WriteLine("change");
                int latest=readPort();
                var stop=ByName("Stop selected server process trees");
                if(!stop.IsEnabled || latest==changed)throw new InvalidOperationException("Fixture did not change.");
                bool submitted=false;
                window.Dispatcher.BeginInvoke(new Action(delegate{Click(stop);submitted=true;}));
                WaitForUi(()=>submitted && !(bool)Field("acting"));
                Check("[RECHECK] stale selection cannot stop the new listener",
                    !owned.HasExited && server().Port==latest && Rows().Any(row=>(string)row.Tag=="server-"+key));
                ProjectLinkWorkflow(storage,key,delegate{
                    int previous=server().Port;
                    owned.StandardInput.WriteLine("change");
                    if(readPort()==previous)throw new InvalidOperationException("Fixture port did not change.");
                },refresh,delegate{
                    owned.StandardInput.Close();
                    if(!owned.WaitForExit(3000))throw new TimeoutException("Fixture listener did not exit.");
                });
            }finally{
                if(!owned.HasExited){owned.StandardInput.Close();if(!owned.WaitForExit(3000)){owned.Kill();owned.WaitForExit(3000);}}
            }
        }
    }
    static void RefreshDuringSave(){
        var listener=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,0);
        listener.Start();
        try {
            int port=((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
            Click(ByName("Settings (Ctrl+,)"));
            All(Body()).OfType<CheckBox>().Single(c=>(string)c.Tag=="check-Show all user TCP listeners").IsChecked=true;
            System.Threading.Tasks.Task pending=null;
            window.Dispatcher.BeginInvoke(new Action(delegate {
                pending=panel.Refresh();
                Click(ByName("Save preferences"));
            }));
            Pump();
            var timeout=System.Diagnostics.Stopwatch.StartNew();
            while((pending==null||!pending.IsCompleted||(bool)Field("scanning"))&&timeout.ElapsedMilliseconds<5000){
                Pump();
                Thread.Sleep(10);
            }
            Layout();
            Check("[INFLIGHT] saving the listener filter during a scan displays the test listener without another timer tick",
                pending!=null && pending.Status==System.Threading.Tasks.TaskStatus.RanToCompletion && All(Body()).OfType<TextBlock>().Any(t=>t.Text==":"+port));
        } finally {listener.Stop();}
    }
    static string StartupRegistry(string storage){return @"Software\WhatThePort.UiStartup."+Path.GetFileName(storage);}
    static ComboBox LanguageChoice(){return All(Body()).OfType<ComboBox>().Single(c=>(string)c.Tag=="select-LANGUAGE / 언어");}
    static void ChooseLanguage(string choice){var language=LanguageChoice();language.Focus();language.IsDropDownOpen=true;language.SelectedItem=choice;Layout();Pump();}
    static void LanguagePreviewTests(string storage){
        Invoke("Navigate","list");
        Click(ByName("Settings (Ctrl+,)"));
        var startup=All(Body()).OfType<System.Windows.Controls.Primitives.ToggleButton>().Single(t=>(string)t.Tag=="startup");startup.IsChecked=true;
        Click(ByName("Discard changes"));Check("cancel leaves actual isolated startup registration off",!WhatThePort.StartupRegistration.IsEnabled(Path.Combine(storage,"startup"),StartupRegistry(storage)));
        Click(ByName("Settings (Ctrl+,)"));startup=All(Body()).OfType<System.Windows.Controls.Primitives.ToggleButton>().Single(t=>(string)t.Tag=="startup");startup.IsChecked=true;
        All(Body()).OfType<Slider>().Single(s=>(string)s.Tag=="opacity").Value=70;Click(ByName("Save preferences"));
        Check("save applies actual isolated startup registration and opacity",WhatThePort.StartupRegistration.IsEnabled(Path.Combine(storage,"startup"),StartupRegistry(storage))&&new WhatThePort.Store(storage).LoadSettings().PanelOpacity==70);
        string savedCommand;using(var key=Registry.CurrentUser.OpenSubKey(StartupRegistry(storage)))savedCommand=(string)key.GetValue("What the Port");
        Click(ByName("Settings (Ctrl+,)"));All(Body()).OfType<Slider>().Single(s=>(string)s.Tag=="opacity").Value=75;Click(ByName("Save preferences"));
        using(var key=Registry.CurrentUser.OpenSubKey(StartupRegistry(storage)))Check("saving unrelated preferences preserves registry startup without lnk files",new WhatThePort.Store(storage).LoadSettings().PanelOpacity==75&&(string)key.GetValue("What the Port")==savedCommand&&!Directory.Exists(Path.Combine(storage,"startup")));
        string older=Path.Combine(storage,"WhatThePort-v0.0.0.exe");File.WriteAllText(older,"fixture");
        WhatThePort.StartupRegistration.Set(true,older,Path.Combine(storage,"startup"),StartupRegistry(storage));
        Click(ByName("Settings (Ctrl+,)"));
        Check("old startup target offers explicit rebind and identifies the registered file",AutomationProperties.GetHelpText(ByName("Use this version at sign-in")).Contains("WhatThePort-v0.0.0.exe"));
        Click(ByName("Save preferences"));
        Check("[REBIND] unrelated save leaves previous startup executable registered",WhatThePort.StartupRegistration.UsesExecutable(older,StartupRegistry(storage)));
        Click(ByName("Settings (Ctrl+,)"));Click(ByName("Use this version at sign-in"));Click(ByName("Discard changes"));
        Check("discard leaves previous startup executable registered",WhatThePort.StartupRegistration.UsesExecutable(older,StartupRegistry(storage)));
        Click(ByName("Settings (Ctrl+,)"));Click(ByName("Use this version at sign-in"));Click(ByName("Save preferences"));
        Check("explicit rebind saves current executable for sign-in",WhatThePort.StartupRegistration.UsesExecutable(Assembly.GetEntryAssembly().Location,StartupRegistry(storage)));
        Click(ByName("Settings (Ctrl+,)"));All(Body()).OfType<System.Windows.Controls.Primitives.ToggleButton>().Single(t=>(string)t.Tag=="startup").IsChecked=false;Click(ByName("Save preferences"));
        Check("startup toggle off removes isolated registration",!WhatThePort.StartupRegistration.IsEnabled(Path.Combine(storage,"startup"),StartupRegistry(storage)));
        string blockedShortcut=Path.Combine(storage,"startup","What the Port.lnk");Directory.CreateDirectory(blockedShortcut);
        Click(ByName("Settings (Ctrl+,)"));All(Body()).OfType<System.Windows.Controls.Primitives.ToggleButton>().Single(t=>(string)t.Tag=="startup").IsChecked=true;All(Body()).OfType<TextBox>().First().Text="17";Click(ByName("Save preferences"));
        Check("failed startup registration rolls back persisted preferences",Title()=="Settings"&&new WhatThePort.Store(storage).LoadSettings().ScanSeconds==3&&!String.IsNullOrEmpty(Message()));
        Directory.Delete(blockedShortcut);Click(ByName("Discard changes"));
        Click(ByName("Settings (Ctrl+,)"));ChooseLanguage("한국어");Click(ByName("설정 저장"));
        string preferences=Path.Combine(storage,"settings.json"),saved=File.ReadAllText(preferences);
        Click(ByName("설정 (Ctrl+,)"));
        All(Body()).OfType<TextBox>().First().Text="unfinished";
        All(Body()).OfType<CheckBox>().First().IsChecked=true;
        All(Body()).OfType<ComboBox>().Single(c=>(string)c.Tag=="select-AUTOMATIC CLEAN UP").SelectedIndex=1;
        Click(ByName("설정 저장"));
        ChooseLanguage("English");
        Check("language preview immediately translates labels, header and actions",Title()=="Settings"&&String.Equals(window.Language.IetfLanguageTag,"en-US",StringComparison.OrdinalIgnoreCase)&&ByName("Discard changes")!=null&&ByName("Save preferences")!=null&&AutomationProperties.GetName(All(Body()).OfType<TextBox>().First())=="SAMPLE INTERVAL · seconds (1–30)");
        CheckNames("language preview preserves accessible controls");
        Check("language preview also translates the existing validation notice",Message()=="Enter valid numbers for the sampling and alert thresholds.");
        Check("language preview preserves incomplete input and other unsaved preferences",All(Body()).OfType<TextBox>().First().Text=="unfinished"&&All(Body()).OfType<CheckBox>().First().IsChecked==true&&All(Body()).OfType<ComboBox>().Single(c=>(string)c.Tag=="select-AUTOMATIC CLEAN UP").SelectedItem.ToString()=="Ask");
        Check("preview never saves or changes active monitoring settings",File.ReadAllText(preferences)==saved&&((WhatThePort.Settings)Field("settings")).Language=="ko"&&((WhatThePort.Settings)Field("settings")).Cleanup=="Off");
        CaptureVisual((FrameworkElement)window.Content,"settings-language-preview-en");
        ChooseLanguage("한국어");ChooseLanguage("English");
        Check("[DRAFT] repeated language previews preserve draft values",All(Body()).OfType<TextBox>().First().Text=="unfinished");
        window.Hide();Invoke("SuspendWindow");panel.ShowFromLaunch();Layout();
        Check("hiding settings preserves the preview and draft",Title()=="Settings"&&All(Body()).OfType<TextBox>().First().Text=="unfinished");
        Click(ByName("Discard changes"));Check("Cancel restores Korean without saving preview",ByName("설정 (Ctrl+,)")!=null&&String.Equals(window.Language.IetfLanguageTag,"ko-KR",StringComparison.OrdinalIgnoreCase)&&File.ReadAllText(preferences)==saved);
        CaptureVisual((FrameworkElement)window.Content,"footer-shortcut-ko");
        Click(ByName("설정 (Ctrl+,)"));
        Check("cancelled draft is discarded on reopening settings",LanguageChoice().SelectedItem.ToString()=="한국어"&&All(Body()).OfType<TextBox>().First().Text=="3"&&All(Body()).OfType<CheckBox>().First().IsChecked==false);
        ChooseLanguage("English");Click((Button)window.FindName("Back"));Check("Back also cancels language preview",ByName("설정 (Ctrl+,)")!=null);
        Click(ByName("설정 (Ctrl+,)"));ChooseLanguage("English");Press(Key.Escape);Check("Escape also cancels language preview",ByName("설정 (Ctrl+,)")!=null);
        Click(ByName("설정 (Ctrl+,)"));ChooseLanguage("English");Click(ByName("Save preferences"));
        Check("Save persists the previewed language",new WhatThePort.Store(storage).LoadSettings().Language=="en"&&ByName("Settings (Ctrl+,)")!=null);
    }
    static IEnumerable<DependencyObject> Visuals(DependencyObject root){yield return root;for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)foreach(var child in Visuals(VisualTreeHelper.GetChild(root,i)))yield return child;}
    static void ToolTipTests(){
        var strings=new Strings("ko");string reason="Terminal, agent, system, database or container process. Stop it in its own app.";
        string heading=(string)((TextBlock)window.FindName("Title")).ToolTip;
        Check("tooltip sentence breaks preserve paths, URLs and decimal points",ToolTipTextConverter.Sentences("Drag to move. Position is saved.")=="Drag to move.\nPosition is saved."&&ToolTipTextConverter.Sentences("위치 변경·저장. 방향키로도 이동 가능.")=="위치 변경·저장.\n방향키로도 이동 가능."&&ToolTipTextConverter.Sentences(@"C:\project. folder\app.js")==@"C:\project. folder\app.js"&&ToolTipTextConverter.Sentences(@"\\server\project. folder\app.js")==@"\\server\project. folder\app.js"&&ToolTipTextConverter.Sentences("https://my-preview.vercel.app")=="https://my-preview.vercel.app"&&ToolTipTextConverter.Sentences("Memory 1.5 GB. CPU 0.1%.")=="Memory 1.5 GB.\nCPU 0.1%.");
        foreach(string text in new[]{strings.T(reason),reason,@"C:\projects\"+new string('x',150)+@"\development-server",heading,strings.T(heading)}){
            // WPF creates string tooltips outside the window tree; do not assign a style in the test.
            var tip=new ToolTip{Content=text,PlacementTarget=window};TextBlock.SetTextAlignment(tip,TextAlignment.Center);
            try{
                tip.IsOpen=true;Pump();tip.UpdateLayout();
                var block=Visuals(tip).OfType<TextBlock>().First();
                bool longText=text!=heading&&text!=strings.T(heading);
                Check("tooltip preserves complete left-aligned text and wraps long content within the panel width",block.Text.Replace("\n"," ")==text&&block.TextAlignment==TextAlignment.Left&&(!longText||block.ActualHeight>18)&&block.ActualWidth<=314.5&&tip.ActualWidth<=340.5);
                if(text==strings.T(reason))CaptureVisual(tip,"tooltip-protection-ko");
                if(text==heading)CaptureVisual(tip,"tooltip-title-command");
                if(text==strings.T(heading))CaptureVisual(tip,"tooltip-title-command-ko");
            }finally{tip.IsOpen=false;Pump();}
        }
        // Open the automatic string tooltip through WPF, then detach its owner as a refresh does.
        var owner=new TextBlock{Text="Temporary tooltip owner",ToolTip=strings.T(reason)};Body().Children.Add(owner);Layout();
        var serviceType=typeof(ToolTip).Assembly.GetType("System.Windows.Controls.PopupControlService");
        var service=serviceType.GetProperty("Current",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null,null);
        try{
            serviceType.GetMethod("ShowToolTip",PrivateInstance).Invoke(service,new object[]{owner,false});Pump();
            var tip=(ToolTip)serviceType.GetProperty("CurrentToolTip",PrivateInstance).GetValue(service,null);
            Body().Children.Remove(owner);Layout();Pump();tip.UpdateLayout();
            Check("[TOOLTIP] automatic tooltip retains dark wrapping style when refresh removes its owner",tip.MaxWidth==340&&Visuals(tip).OfType<TextBlock>().Any(t=>t.TextWrapping==TextWrapping.Wrap));
            CaptureVisual(tip,"tooltip-after-refresh");
        }finally{serviceType.GetMethod("DismissToolTips",PrivateInstance).Invoke(service,null);Body().Children.Remove(owner);Pump();}
    }
    static void CaptureVisual(FrameworkElement visual,string name){
        visual.UpdateLayout();string folder=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"..","artifacts","screenshots");Directory.CreateDirectory(folder);
        var bitmap=new RenderTargetBitmap((int)Math.Ceiling(visual.ActualWidth*1.5),(int)Math.Ceiling(visual.ActualHeight*1.5),144,144,PixelFormats.Pbgra32);bitmap.Render(visual);
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using(var file=File.Create(Path.Combine(folder,name+".png")))encoder.Save(file);
    }
    static void LaunchVisibilityTests(){
        // Use a normal demo panel: snapshot panels intentionally suppress auto-hide.
        window.Hide();panel=new WhatThePort.App.Panel(true,false,null,"en");window=panel.Window;window.Opacity=0;
        var deactivate=typeof(WhatThePort.App.Panel).GetMethod("OnDeactivated",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance);
        panel.ShowFromLaunch();Layout();deactivate.Invoke(panel,new object[]{window,EventArgs.Empty});
        Check("[LAUNCH] explicit launch remains visible if another window takes focus",window.IsVisible);
        var mouse=new MouseButtonEventArgs(Mouse.PrimaryDevice,0,MouseButton.Left){RoutedEvent=Mouse.PreviewMouseDownEvent};window.RaiseEvent(mouse);
        deactivate.Invoke(panel,new object[]{window,EventArgs.Empty});
        Check("normal auto-hide resumes after user interaction",!window.IsVisible);
        panel.ShowFromLaunch();Layout();Click((Button)window.FindName("Hide"));Check("explicit close still hides a newly launched panel",!window.IsVisible);
        panel.ShowFromLaunch();Layout();((Button)window.FindName("Back")).Focus();Press(Key.Escape);Check("Escape still hides a newly launched panel",!window.IsVisible);
        panel.Show();Layout();deactivate.Invoke(panel,new object[]{window,EventArgs.Empty});Check("ordinary tray or hotkey opening retains auto-hide",!window.IsVisible);
    }
    static void HeaderTests(){
        using(var icon=System.Drawing.Icon.ExtractAssociatedIcon(typeof(WhatThePort.App.Panel).Assembly.Location))using(var bitmap=icon.ToBitmap()){
            bool gold=false;
            for(int y=0;y<bitmap.Height;y++)for(int x=0;x<bitmap.Width;x++){var pixel=bitmap.GetPixel(x,y);if(pixel.A==255&&pixel.R==255&&pixel.G==194&&pixel.B==91)gold=true;}
            Check("[ICON] executable has branded Windows file icon",gold);
        }
        var heading=(TextBlock)window.FindName("Title");string original=heading.Text;
        Check("home heading identifies the app",original=="What the Port"&&window.Title==original);
        foreach(string text in new[]{"What the Port","설정","An exceptionally long project name for the server detail"}){
            heading.Text=text;Layout();var at=heading.TranslatePoint(new Point(),window);
            var back=(Button)window.FindName("Back");var pin=(Button)window.FindName("Pin");
            Check("header stays centered without overlapping controls: "+text,Near(at.X+heading.ActualWidth/2,window.ActualWidth/2)&&heading.TextAlignment==TextAlignment.Center&&at.X>=back.TranslatePoint(new Point(back.ActualWidth,0),window).X&&at.X+heading.ActualWidth<=pin.TranslatePoint(new Point(),window).X);
        }
        heading.Text=original;Layout();
    }
    static void LocalizationTests(){
        var snapshot=WhatThePort.App.Demo.Create();snapshot.Servers[0].Name="Settings";snapshot.Servers[0].Protected=true;snapshot.Servers[0].ProtectionReason="This app or a parent process. Stopping it could close your working session.";
        typeof(WhatThePort.App.Panel).GetField("current",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).SetValue(panel,snapshot);Rerender();
        var regular=All(Body()).OfType<Grid>().First(g=>(g.Tag as string)=="row-"+snapshot.Servers[0].Key);
        var marker=regular.Children.OfType<TextBlock>().Single(e=>e.Text=="◇");
        var portText=regular.Children.OfType<TextBlock>().Single(e=>e.Text==":"+snapshot.Servers[0].Port);
        double markerCenter=Displayed(marker).Top+Displayed(marker).Height/2;
        double portCenter=Displayed(portText).Top+Displayed(portText).Height/2;
        double[] x=regular.Children.OfType<FrameworkElement>().Where(e=>Grid.GetColumn(e)>0).Select(e=>e.TranslatePoint(new Point(),window).X).ToArray();
        Click(ByName("Select servers to stop (C)"));
        var cleanup=All(Body()).OfType<Grid>().First(g=>(g.Tag as string)=="row-"+snapshot.Servers[0].Key);
        double[] y=cleanup.Children.OfType<FrameworkElement>().Where(e=>Grid.GetColumn(e)>0).Select(e=>e.TranslatePoint(new Point(),window).X).ToArray();
        Check("[COLUMNS] list and cleanup columns retain identical positions",x.Length==y.Length&&x.Zip(y,(a,b)=>Near(a,b)).All(equal=>equal));
        var checkbox=cleanup.Children.OfType<CheckBox>().Single();
        var cleanupPort=cleanup.Children.OfType<TextBlock>().Single(e=>e.Text==":"+snapshot.Servers[0].Port);
        Check("[ALIGN] shield and checkbox centers align with port numbers",Near(markerCenter,portCenter)&&
            Near(Displayed(checkbox).Top+Displayed(checkbox).Height/2,Displayed(cleanupPort).Top+Displayed(cleanupPort).Height/2));
        var protectedBox=All(Body()).OfType<CheckBox>().First();
        Check("protected checkbox explains why without enabling stop",!protectedBox.IsEnabled&&ToolTipService.GetShowOnDisabled(protectedBox)&&AutomationProperties.GetHelpText(protectedBox).Contains("parent process"));
        Press(Key.Escape);Click(ByName("Settings (Ctrl+,)"));
        All(Body()).OfType<ComboBox>().Single(c=>(string)c.Tag=="select-LANGUAGE / 언어").SelectedItem="한국어";
        Click(ByName("설정 저장"));
        Check("language save immediately translates header and feedback",Title()=="What the Port"&&Message().Contains("설정"));
        Check("project names are never translated",All(Body()).OfType<TextBlock>().Any(t=>t.Text=="Settings"));
        Check("Korean accessibility names include header and settings",AutomationProperties.GetName((Button)window.FindName("Back"))=="서버 목록"&&ByName("설정 (Ctrl+,)")!=null);
        Click(Rows().First());var chart=All(Body()).OfType<Chart>().First();
        Check("protected detail exposes a persistent explanation card",All(Body()).OfType<Border>().Any(b=>(string)b.Tag=="protection-reason")&&All(Body()).OfType<TextBlock>().Any(t=>t.Text.Contains("작업 세션")&&t.TextWrapping==TextWrapping.Wrap&&t.TextTrimming==TextTrimming.None));
        CaptureVisual((FrameworkElement)window.Content,"protected-detail-ko");
        Check("Korean chart exposes samples and keyboard instructions",UIElementAutomationPeer.CreatePeerForElement(chart).GetName().Contains("측정값")&&UIElementAutomationPeer.CreatePeerForElement(chart).GetHelpText().Contains("방향키"));
        Click(ByName("프로젝트 연결 관리 및 로컬 URL 복사"));Check("Korean project link labels",Title()=="프로젝트 연결"&&All(Body()).OfType<TextBox>().Any(t=>AutomationProperties.GetName(t)=="세션 ID"));
        Press(Key.Escape);Press(Key.Escape);Click(ByName("종료할 서버 선택 (C)"));Check("Korean cleanup identifies protected rows",All(Body()).OfType<TextBlock>().Any(t=>t.Text.Contains("보호됨 · 종료 불가")));
        Press(Key.Escape);Click(ByName("설정 (Ctrl+,)"));
        var sample=All(Body()).OfType<TextBox>().First();sample.Text="bad";Click(ByName("설정 저장"));Check("invalid numeric input has Korean feedback",Message().Contains("올바른 숫자"));sample.Text="3";
        var modes=All(Body()).OfType<ComboBox>().Single(c=>(string)c.Tag=="select-AUTOMATIC CLEAN UP");Check("cleanup options are localized",modes.Items.Cast<string>().SequenceEqual(new[]{"끄기","알림 후 직접 선택","자동 종료"}));
        All(Body()).OfType<ComboBox>().Single(c=>(string)c.Tag=="select-LANGUAGE / 언어").SelectedItem="English";
        Click(ByName("Save preferences"));Check("English can be restored without restart",Title()=="What the Port"&&ByName("Settings (Ctrl+,)")!=null);
        var strings=new Strings("ko");var outcome=new WhatThePort.StopResult{Port=3000,ListenerStopped=true,Stopped=1};outcome.Errors.Add("Access denied");
        Check("partial stop feedback cannot claim total failure or total success",strings.StopSummary(outcome).Contains("일부 종료")&&strings.StopSummary(outcome).Contains("서버 본체 종료")&&strings.StopSummary(outcome).Contains("오류 1건"));
        foreach(var s in snapshot.Servers)s.Protected=true;Rerender();Click(ByName("Select servers to stop (C)"));
        Check("all-protected list prevents selecting or stopping any server",!ByName("Stop selected server process trees").IsEnabled&&All(Body()).OfType<CheckBox>().All(c=>!c.IsEnabled));
        Check("header focus controls stay compact",((Button)window.FindName("Pin")).ActualHeight==32);
    }
    static void NativePlacementTests(){
        PanelPlacement.Place(window,594,null,true,false);Layout();
        var first=PanelPlacement.PhysicalBounds(window);var primary=System.Windows.Forms.Screen.PrimaryScreen.WorkingArea;
        Check("first opening uses primary monitor physical work area",first.Left>=primary.Left&&first.Right<=primary.Right+1&&first.Top>=primary.Top&&first.Bottom<=primary.Bottom+1);
        foreach(var screen in System.Windows.Forms.Screen.AllScreens){
            var area=screen.WorkingArea;PanelPlacement.Place(window,716,new Point(area.Left+30,area.Bottom-20),true,false);Layout();Pump();
            var actual=PanelPlacement.PhysicalBounds(window);
            Check("saved placement fits connected monitor "+screen.DeviceName,actual.Left>=area.Left-1&&actual.Right<=area.Right+1&&actual.Top>=area.Top-1&&actual.Bottom<=area.Bottom+1);
        }
        PanelPlacement.Place(window,594,null,true,false);Layout();
        var saved=new Point(first.Left-30,first.Bottom-20);
        PanelPlacement.Place(window,594,saved,true,false);Layout();var moved=PanelPlacement.PhysicalBounds(window);
        window.Hide();window.Show();PanelPlacement.Place(window,594,saved,true,true);Layout();var reopened=PanelPlacement.PhysicalBounds(window);
        Check("saved physical position survives hiding and tray reopening",Near(moved.Left,reopened.Left)&&Near(moved.Bottom,reopened.Bottom));
        PanelPlacement.Place(window,704,saved,false,false);Layout();var detail=PanelPlacement.PhysicalBounds(window);
        Check("native detail placement preserves physical bottom",Near(detail.Bottom,reopened.Bottom));
        PanelPlacement.Place(window,594,new Point(-900000,-900000),true,false);Layout();var work=PanelPlacement.WorkArea(window);
        Check("disconnected monitor position returns to visible work area",window.Left>=work.Left-1&&window.Top>=work.Top-1);
        PanelPlacement.Place(window,594,null,true,false);Layout();
    }
    static void KeyboardTests(){
        window.Activate();Pump();Rows().First().Focus();
        Press(Key.Enter);Check("Enter opens focused server without mouse",Title()=="menubar port monitor");
        var chart=All(Body()).OfType<Chart>().First();chart.Focus();Press(Key.Home);
        Check("chart Home selects first sample",chart.SelectedTime==chart.Samples.First().At);
        Press(Key.Right);Check("chart Right selects next sample",chart.SelectedTime==chart.Samples[1].At);
        var peer=UIElementAutomationPeer.CreatePeerForElement(chart);
        Check("chart screen reader alternative includes value and navigation",peer.GetName().Contains("Sample 2 of")&&peer.GetName().Contains("Memory")&&peer.GetHelpText().Contains("Left and Right"));
        var time=chart.SelectedTime;Rerender();chart=All(Body()).OfType<Chart>().First();
        Check("live refresh preserves chart focus and sample",chart.IsKeyboardFocused&&chart.SelectedTime==time);
        Press(Key.End);Check("chart End selects latest sample",chart.SelectedTime==chart.Samples.Last().At);
        var action=ByName("Open local server (O)");action.Focus();Rerender();
        Check("live refresh preserves footer button focus",ByName("Open local server (O)").IsKeyboardFocused);
        Press(Key.Enter);Check("keyboard activates action with feedback",Message().Contains("simulated"));
        Press(Key.Escape);Check("Escape returns to focused server row",Title()=="What the Port"&&Rows().First().IsKeyboardFocused);
        var pin=(Button)window.FindName("Pin");pin.Focus();
        var visited=new HashSet<DependencyObject>();
        for(int i=0;i<30;i++){var focused=Keyboard.FocusedElement as UIElement;if(focused==null)break;visited.Add(focused);focused.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));}
        Check("Tab traversal reaches server rows and footer",visited.Contains(Rows().First())&&visited.Contains(ByName("Select servers to stop (C)"))&&visited.Contains(ByName("Settings (Ctrl+,)")));
        Press(Key.C);var check=All(Body()).OfType<CheckBox>().First();check.Focus();bool before=check.IsChecked==true;Press(Key.Space);
        Check("[SPACE] Space toggles cleanup selection",All(Body()).OfType<CheckBox>().First().IsChecked!=before);
        Press(Key.Escape);Rows().First().Focus();
    }
    static void CheckNames(string label){
        var controls=All(window).OfType<Control>().Where(c=>c.IsVisible&&(c is Button||c is System.Windows.Controls.Primitives.ToggleButton||c is ComboBox||c is TextBox||c is Expander||c is Slider));
        Check(label,controls.All(c=>{var peer=UIElementAutomationPeer.CreatePeerForElement(c);return peer!=null&&!String.IsNullOrWhiteSpace(peer.GetName());}));
        var tagged=controls.Where(c=>c.Tag is string).ToList();
        Check(label+" with stable unique automation IDs",tagged.All(c=>UIElementAutomationPeer.CreatePeerForElement(c).GetAutomationId()==(string)c.Tag)&&tagged.Select(c=>AutomationProperties.GetAutomationId(c)).Distinct().Count()==tagged.Count);
    }
    static void Rerender(){typeof(WhatThePort.App.Panel).GetMethod("Render",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance).Invoke(panel,new object[]{false});Layout();Pump();}
    static void Pump(){var frame=new System.Windows.Threading.DispatcherFrame();window.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,new Action(()=>frame.Continue=false));System.Windows.Threading.Dispatcher.PushFrame(frame);}
    static void Press(Key key){
        var target=Keyboard.FocusedElement as UIElement;if(target==null)throw new Exception("No keyboard focus for "+key);
        var source=PresentationSource.FromVisual(window);
        var preview=new KeyEventArgs(Keyboard.PrimaryDevice,source,0,key){RoutedEvent=Keyboard.PreviewKeyDownEvent};target.RaiseEvent(preview);
        if(!preview.Handled){target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,source,0,key){RoutedEvent=Keyboard.KeyDownEvent});target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,source,0,key){RoutedEvent=Keyboard.KeyUpEvent});}
        Layout();Pump();
    }
    static void PlacementTests(){
        var work=new Rect(0,0,1920,1040);
        var list=PanelPlacement.Calculate(work,new Size(440,594),null);
        var detail=PanelPlacement.Calculate(work,new Size(440,704),list);
        Check("taller view keeps bottom and moves upward",Near(list.Bottom,detail.Bottom)&&Near(list.Top-detail.Top,110));
        var returned=PanelPlacement.Calculate(work,new Size(440,594),detail);
        Check("shorter view returns to original bounds",returned==list);
        var moved=new Rect(200,250,440,594);
        var movedDetail=PanelPlacement.Calculate(work,new Size(440,704),moved);
        Check("navigation respects manually moved panel",Near(movedDetail.Left,moved.Left)&&Near(movedDetail.Bottom,moved.Bottom));
        var shortWork=new Rect(0,0,1280,640);
        var clipped=PanelPlacement.Calculate(shortWork,new Size(440,716),null);
        Check("short display caps height above taskbar",Near(clipped.Height,616)&&Near(clipped.Top,12)&&Near(clipped.Bottom,628));
        var leftMonitor=new Rect(-1920,40,1920,1000);
        var secondary=PanelPlacement.Calculate(leftMonitor,new Size(440,716),null);
        Check("secondary monitor with negative origin and top taskbar",leftMonitor.Contains(secondary)&&Near(secondary.Right,-12)&&Near(secondary.Bottom,1028));
        var upper=new Rect(-900,64,440,460);
        var upperLarge=PanelPlacement.Calculate(leftMonitor,new Size(560,720),upper,12,true);
        var upperSmall=PanelPlacement.Calculate(leftMonitor,new Size(344,460),upperLarge,12,true);
        Check("[ANCHOR] top anchor respects negative monitor origin and top taskbar",Near(upperLarge.Top,upper.Top)&&Near(upperSmall.Top,upper.Top));
        var topClamped=PanelPlacement.Calculate(shortWork,new Size(560,720),new Rect(40,80,344,460),12,true);
        Check("top anchor clamps to short work area",shortWork.Contains(topClamped)&&Near(topClamped.Top,12)&&Near(topClamped.Bottom,628));
        var sideTaskbar=new Rect(60,0,1220,720);
        var corrected=PanelPlacement.Calculate(sideTaskbar,new Size(440,716),new Rect(-100,200,440,594));
        Check("side taskbar and offscreen bounds are clamped",sideTaskbar.Contains(corrected)&&Near(corrected.Left,72));
        foreach(double scale in new[]{1.0,1.25,1.5,2.0}){
            var dipWork=PanelPlacement.ToDips(new Rect(0,0,1920,1040),new Matrix(1/scale,0,0,1/scale,0,0));
            var fit=PanelPlacement.Calculate(dipWork,new Size(440,716),null);
            Check("physical work area conversion at "+(scale*100)+"% DPI",Near(fit.Bottom*scale,1040-12*scale)&&fit.Top>=12&&dipWork.Contains(fit));
        }
    }
    static bool Near(double a,double b){return Math.Abs(a-b)<1;}
    static void CheckPlacement(string name,double bottom){
        var work=PanelPlacement.WorkArea(window);
        var footer=(FrameworkElement)window.FindName("Footer");
        var status=(FrameworkElement)window.FindName("Status");
        var footerPoint=footer.TransformToAncestor(window).Transform(new Point(0,footer.ActualHeight));
        var statusPoint=status.TransformToAncestor(window).Transform(new Point(0,status.ActualHeight));
        Check(name,Near(window.Top+window.ActualHeight,bottom)&&window.Top>=work.Top&&
            window.Top+window.ActualHeight<=work.Bottom+1&&footer.ActualHeight>0&&
            footerPoint.Y<=window.ActualHeight&&statusPoint.Y<=window.ActualHeight);
    }
    static void Check(string name,bool condition){if(condition){passed++;Console.WriteLine("PASS "+name);}else{failed++;Console.WriteLine("FAIL "+name);}}
    static StackPanel Body(){return (StackPanel)window.FindName("Body");}
    static string Title(){return ((TextBlock)window.FindName("Title")).Text;}
    static string Message(){return ((TextBlock)window.FindName("Message")).Text;}
    static IEnumerable<Button> Rows(){return Body().Children.OfType<Button>().Where(b=>b.Tag is string&&((string)b.Tag).StartsWith("server-"));}
    static Button ByName(string name){return All(window).OfType<Button>().First(b=>AutomationProperties.GetName(b)==name);}
    static IEnumerable<DependencyObject> All(DependencyObject node){yield return node;foreach(var next in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>())foreach(var child in All(next))yield return child;}
    static void Click(System.Windows.Controls.Primitives.ButtonBase b){b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));Layout();}
    static void Layout(){window.Measure(new Size(window.Width,window.Height));window.Arrange(new Rect(0,0,window.Width,window.Height));window.UpdateLayout();}
    static System.Windows.Controls.Primitives.ScrollBar ScrollBarFrom(ScrollViewer scroll){return scroll.Template.FindName("PART_VerticalScrollBar",scroll) as System.Windows.Controls.Primitives.ScrollBar;}
}

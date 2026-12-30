using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace WhatThePort.App {
    public sealed partial class Panel {
        bool CanEnterCleanup(){return current.Servers.Count>0 && current.Error==null;}
        void EnterCleanup(){
            if(!CanEnterCleanup())return;
            selected.Clear();
            foreach(var s in current.Servers.Where(s=>Policy.CleanupCandidate(s,settings,DateTime.UtcNow)))selected.Add(s.Key);
            Navigate("cleanup");
        }
        Window Dialog(string caption,double width){
            var dialog=new Window{
                Owner=Window,Title=T(caption),Width=Math.Min(Window.ActualWidth,width),
                MaxHeight=Math.Max(240,PanelPlacement.WorkArea(Window).Height-24),
                WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,AllowsTransparency=true,
                Background=Brushes.Transparent,Foreground=B("#F5F5F7"),FontFamily=Window.FontFamily,
                WindowStartupLocation=WindowStartupLocation.CenterOwner,ShowInTaskbar=false
            };
            dialog.Resources.MergedDictionaries.Add(Window.Resources);
            return dialog;
        }
        static Border DialogFrame(DockPanel layout){
            return new Border{Background=B("#162330"),BorderBrush=B("#425362"),
                BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(14),Child=layout};
        }
        Window ForceStopWindow(Server s){
            var node=s.Processes.OrderBy(p=>p.Depth).First();
            var dialog=Dialog("Force stop",460);
            dialog.SizeToContent=SizeToContent.Height;
            var layout=new DockPanel{Margin=new Thickness(16),LayoutTransform=body.LayoutTransform};
            var heading=Text("Force stop",16,"#F5F5F7");heading.Margin=new Thickness(0,0,0,12);DockPanel.SetDock(heading,Dock.Top);layout.Children.Add(heading);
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
            dialog.Content=DialogFrame(layout);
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
                    var listeners=fresh.Servers.ToDictionary(s=>s.Key);
                    foreach(var target in targets){
                        Server live;
                        if(!listeners.TryGetValue(target.Key,out live)){
                            notes.Add(F(":{0} · no longer listening (already stopped or changed).",target.Port));continue;
                        }
                        if(!ProcessControl.SameStopTarget(target,live,force)){
                            notes.Add(F(":{0} · stop skipped. Check the ports and processes again.",target.Port));continue;
                        }
                        if(automatic&&!Policy.CleanupCandidate(live,config,DateTime.UtcNow)){
                            notes.Add(F(":{0} · automatic cleanup skipped after recheck.",target.Port));continue;
                        }
                        outcomes.Add(force?ProcessControl.ForceStopDetailed(live,Native.ForceStop):ProcessControl.StopDetailed(live,Native.Stop));
                    }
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
                current=result.Item1;
                acting=false;
                if(!automatic)Navigate("list");
                else RefreshVisibleServers();
                string text=String.Join("\n",summaries.Take(2));if(summaries.Count>2||result.Item2.Any(r=>r.Errors.Count>0))text+="\n"+T("Stop result details");
                if(automatic)Notify("Automatic clean up",text);else Notice(text);
                UpdateTray();
            }catch(Exception e){SecurityLog.Write(store.Root,SecurityEvent.ServerStopFailed);Notice("Could not stop servers. "+e.Message);}finally{acting=false;}
        }
        Window StopDetailsWindow(){
            var dialog=Dialog("Stop result details",440);
            dialog.Height=300;
            var layout=new DockPanel{Margin=new Thickness(16),LayoutTransform=body.LayoutTransform};
            var heading=Text("Stop result details",16,"#F5F5F7");heading.Margin=new Thickness(2,2,2,14);DockPanel.SetDock(heading,Dock.Top);layout.Children.Add(heading);
            var close=Button("Close",dialog.Close,"Close");close.Style=(Style)Window.FindResource(typeof(Button));close.Margin=new Thickness(0,12,0,0);DockPanel.SetDock(close,Dock.Bottom);layout.Children.Add(close);
            var text=new TextBox{Text=stopDetails,Style=(Style)Window.FindResource(typeof(TextBox)),IsReadOnly=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Background=B("#101820"),Foreground=B("#F5F5F7"),BorderThickness=new Thickness(0),Padding=new Thickness(10),FontSize=12};AutomationProperties.SetName(text,T("Stop result details"));layout.Children.Add(text);
            dialog.Content=DialogFrame(layout);
            heading.MouseLeftButtonDown+=delegate{dialog.DragMove();};
            dialog.PreviewKeyDown+=delegate(object sender,KeyEventArgs e){if(e.Key==Key.Escape)dialog.Close();};
            return dialog;
        }
        void ShowStopDetails(){
            var dialog=StopDetailsWindow();
            acting=true;try{dialog.ShowDialog();}finally{acting=false;}
        }
    }
}

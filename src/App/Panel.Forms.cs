using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace WhatThePort.App {
    public sealed partial class Panel {
        TextBox Input(string label,string value,StackPanel target=null){
            var host=target??body;
            host.Children.Add(new TextBlock{Text=T(label),FontSize=11,Foreground=B("#A4A6AF"),Margin=new Thickness(4,11,3,6),TextWrapping=TextWrapping.Wrap,MinHeight=target==null?0:30});
            var input=new TextBox{Tag="input-"+label,Text=value??"",Height=34,VerticalContentAlignment=VerticalAlignment.Center,Padding=new Thickness(9,2,9,2),Margin=new Thickness(3,0,3,0)};AutomationProperties.SetName(input,T(label));host.Children.Add(input);return input;
        }
        ComboBox Select(string label,string value,params string[] choices){Caption(label);var combo=new ComboBox{Tag="select-"+label,ItemsSource=choices,SelectedItem=value,Margin=new Thickness(3,0,3,0)};AutomationProperties.SetName(combo,T(label));body.Children.Add(combo);return combo;}
        CheckBox Check(string label,bool value){var check=new CheckBox{Tag="check-"+label,Content=T(label),IsChecked=value,Margin=new Thickness(3,15,0,0)};AutomationProperties.SetName(check,T(label));body.Children.Add(check);return check;}
        StackPanel Percentage(string label,string tag,int minimum,int maximum,int value,Action<int> apply){
            var field=new StackPanel{Margin=new Thickness(3,10,3,0)};
            var header=Columns(-1,40);
            var caption=Text(label,11,"#AABCC9");
            caption.TextWrapping=TextWrapping.Wrap;
            caption.MinHeight=30;
            Cell(header,caption,0);
            var number=Mono(value+"%",12,"#8CE5DB");
            number.HorizontalAlignment=HorizontalAlignment.Right;
            Cell(header,number,1);
            field.Children.Add(header);
            var slider=new Slider{
                Minimum=minimum,Maximum=maximum,Value=value,TickFrequency=5,IsSnapToTickEnabled=true,
                SmallChange=5,LargeChange=10,Margin=new Thickness(3,0,3,0),Tag=tag
            };
            slider.SetResourceReference(FrameworkElement.MinHeightProperty,"ControlHitSize");
            AutomationProperties.SetName(slider,T(label));
            AutomationProperties.SetAutomationId(slider,tag);
            slider.ValueChanged+=delegate{
                int percentage=(int)slider.Value;
                number.Text=percentage+"%";
                apply(percentage);
            };
            field.Children.Add(slider);
            return field;
        }
        static double ParseThreshold(string value){
            return Double.Parse(value.Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture);
        }
        void SettingsView(){
            string executable=System.Reflection.Assembly.GetEntryAssembly().Location;
            if(settingsDraft==null){
                bool registered=!demo&&StartupRegistration.IsEnabled(startupFolder,startupRegistryPath);
                settingsDraft=new SettingsDraft{Language=settings.Language,Scan=settings.ScanSeconds.ToString(),Memory=settings.MemoryGB.ToString(CultureInfo.InvariantCulture),Growth=settings.GrowthMB.ToString(),Cpu=settings.CpuPercent.ToString(),Idle=settings.IdleHours.ToString(CultureInfo.InvariantCulture),Notifications=settings.Notifications,Cleanup=settings.Cleanup,Terminal=settings.Terminal,AllListeners=settings.AllListeners,Startup=registered,InitialStartup=registered,StartupMismatch=registered&&!StartupRegistration.UsesExecutable(executable,startupRegistryPath),Opacity=settings.PanelOpacity??100,FontScale=settings.FontScale??100};
            }
            var draft=settingsDraft;
            title.Text=T("Settings");
            var language=Select("LANGUAGE / 언어",draft.Language=="ko"?"한국어":"English","한국어","English");
            var appearance=new UniformGrid{Columns=2};
            body.Children.Add(appearance);
            appearance.Children.Add(Percentage("FONT SIZE","font-scale",80,125,draft.FontScale,delegate(int value){
                draft.FontScale=value;
                ApplyFontScale();
            }));
            appearance.Children.Add(Percentage("BACKGROUND OPACITY","opacity",40,100,draft.Opacity,delegate(int value){
                draft.Opacity=value;
                ApplyOpacity(value);
            }));
            var fields=new UniformGrid{Columns=2};var cells=new StackPanel[4];for(int i=0;i<4;i++){cells[i]=new StackPanel();fields.Children.Add(cells[i]);}body.Children.Add(fields);
            var scan=Input("SAMPLE INTERVAL · seconds (1–30)",draft.Scan,cells[0]);
            var memory=Input("MEMORY ALERT · GB",draft.Memory,cells[1]);
            var growth=Input("GROWTH ALERT · MB / 10 min (0 = off)",draft.Growth,cells[2]);
            var cpu=Input("CPU ALERT · % of this computer",draft.Cpu,cells[3]);
            var notify=Check("Desktop notifications",draft.Notifications);
            string[] modes={"Off","Ask","Automatic"};var cleanup=Select("AUTOMATIC CLEAN UP",T(draft.Cleanup),modes.Select(T).ToArray());
            const string askWarning="Turn on desktop notifications to use Ask, or turn cleanup off.";
            Func<bool> needsNotifications=()=>modes[cleanup.SelectedIndex]=="Ask" && notify.IsChecked!=true;
            Action updateWarning=delegate{
                if(needsNotifications())Notice(askWarning);
                else if(pendingNotice==askWarning)Notice(null);
            };
            cleanup.SelectionChanged+=delegate{updateWarning();};
            notify.Checked+=delegate{updateWarning();};
            notify.Unchecked+=delegate{updateWarning();};
            updateWarning();
            var idle=Input("IDLE THRESHOLD · hours (0.05–720)",draft.Idle);
            AutomationProperties.SetHelpText(cleanup,T("Only continuously observed idle servers are eligible. Protected and alerting servers are never stopped automatically."));
            Rule();
            var terminal=Select("PREFERRED TERMINAL",draft.Terminal,"PowerShell","Windows Terminal");
            var all=Check("Show all user TCP listeners",draft.AllListeners);
            var startupRow=Columns(-1,46);
            startupRow.Margin=new Thickness(3,16,3,0);
            var startupLabel=Text("Start when I sign in to Windows",12,"#F5F5F7");
            startupLabel.TextWrapping=TextWrapping.Wrap;
            Cell(startupRow,startupLabel,0);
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
            var snooze=Button(SnoozeLabel(),delegate{
                draft.PauseAlerts=draft.PauseAlerts.HasValue?(bool?)null:DateTime.UtcNow>=snoozeUntil;
                UpdateSnoozeControls();
            },"Pause or resume resource notifications");snooze.Margin=new Thickness(3,18,3,4);body.Children.Add(snooze);
            var position=Button("Reset panel position",delegate{settings.PanelLeft=null;settings.PanelBottom=null;if(!demo)store.SaveSettings(settings);Place(true);Notice("Panel position reset.");},"Reset panel position to primary monitor");position.Margin=new Thickness(3,8,3,4);body.Children.Add(position);
            var buttons=Columns(90,-1);var cancel=Button("Cancel",delegate{Navigate("list");},"Discard changes");cancel.Margin=new Thickness(0,0,8,0);Cell(buttons,cancel,0);
            var save=Button("Save preferences",delegate{
                if(needsNotifications()){
                    notify.Focus();notify.BringIntoView();Notice(askWarning);return;
                }
                var next=new Settings{Language=(string)language.SelectedItem=="English"?"en":"ko",ScanSeconds=Int32.Parse(scan.Text,CultureInfo.InvariantCulture),MemoryGB=ParseThreshold(memory.Text),GrowthMB=Int32.Parse(growth.Text,CultureInfo.InvariantCulture),CpuPercent=Int32.Parse(cpu.Text,CultureInfo.InvariantCulture),IdleHours=ParseThreshold(idle.Text),Notifications=notify.IsChecked==true,Cleanup=modes[cleanup.SelectedIndex],Terminal=(string)terminal.SelectedItem,AllListeners=all.IsChecked==true};
                next.PanelLeft=settings.PanelLeft;next.PanelBottom=settings.PanelBottom;next.PanelWidth=settings.PanelWidth;next.PanelHeight=settings.PanelHeight;next.PanelOpacity=draft.Opacity;next.FontScale=draft.FontScale;next.Validate();
                if(!demo){
                    store.SaveSettings(next,repair:true);
                    try{if(draft.Startup!=draft.InitialStartup||(draft.Startup&&draft.RebindStartup))StartupRegistration.Set(draft.Startup,executable,startupFolder,startupRegistryPath);}
                    catch{store.SaveSettings(settings);throw;}
                }
                if(draft.PauseAlerts.HasValue)snoozeUntil=draft.PauseAlerts.Value?DateTime.UtcNow.AddHours(1):DateTime.MinValue;
                bool filterChanged=next.AllListeners!=settings.AllListeners;
                if(!demo)SecurityLog.Write(store.Root,SecurityEvent.PreferencesSaved);settings=next;strings.Language=settings.Language;UpdateTrayMenu();timer.Interval=TimeSpan.FromSeconds(settings.ScanSeconds);Navigate("list");Notice(demo?"Demo preferences applied for this session.":"Preferences saved.");
                if(filterChanged&&!demo){Task ignored=Refresh();}
            },"Save preferences");Primary(save);Cell(buttons,save,1);footer.Children.Add(buttons);
            language.SelectionChanged+=delegate{
                string chosen=(string)language.SelectedItem=="English"?"en":"ko";if(chosen==draft.Language)return;
                // Keep raw text, including incomplete numeric input, outside the rebuilt controls.
                draft.Language=chosen;draft.Scan=scan.Text;draft.Memory=memory.Text;draft.Growth=growth.Text;draft.Cpu=cpu.Text;draft.Idle=idle.Text;
                draft.Notifications=notify.IsChecked==true;draft.AllListeners=all.IsChecked==true;draft.Cleanup=modes[cleanup.SelectedIndex];draft.Terminal=(string)terminal.SelectedItem;
                language.IsDropDownOpen=false;strings.Language=chosen;Render();Notice(pendingNotice);UpdateTrayMenu();
            };
        }
        void ToggleSnooze(){
            if(settingsDraft!=null)settingsDraft.PauseAlerts=null;
            bool paused=DateTime.UtcNow<snoozeUntil;snoozeUntil=paused?DateTime.MinValue:DateTime.UtcNow.AddHours(1);
            UpdateSnoozeControls();
            UpdateTrayMenu();Notice(paused?"Alerts resumed.":"Alerts snoozed for one hour.");
        }
        string SnoozeLabel(){
            if(settingsDraft!=null && settingsDraft.PauseAlerts.HasValue)
                return T(settingsDraft.PauseAlerts.Value?"Pause for 1 hour on save · Undo":"Resume on save · Undo");
            return DateTime.UtcNow<snoozeUntil?F("Resume alerts · paused until {0}",snoozeUntil.ToLocalTime().ToString("HH:mm")):T("Snooze alerts for 1 hour");
        }
        void UpdateSnoozeControls(){
            if(body==null)return;
            var snooze=Descendants(body).OfType<Button>().FirstOrDefault(b=>(string)b.Tag=="action-Pause or resume resource notifications");if(snooze!=null)snooze.Content=SnoozeLabel();
        }
        void VerifyLinkTarget(Server opened){
            var latest=CurrentServer();
            if(current.Error!=null || latest==null || latest.Key!=opened.Key || latest.Port!=opened.Port ||
               !latest.Ports.SequenceEqual(opened.Ports) || !Scanner.IsCurrentListener(opened))
                throw new InvalidOperationException("The server changed or stopped. Reopen project links from the current server.");
        }
        void LinksView(){
            var s=CurrentServer();if(s==null){Navigate("list");return;}title.Text=T("Project links");
            var context=Columns(-1,70);context.Margin=new Thickness(3,6,3,0);Cell(context,Text(s.Name,13,"#F5F5F7",false),0);var port=Mono(":"+s.Port,13,Format.PortColor(s.Port));port.HorizontalAlignment=HorizontalAlignment.Right;Cell(context,port,1);body.Children.Add(context);
            string linkError;
            var link=ReadProjectLink(s,out linkError);
            var folder=Input("PROJECT FOLDER",s.Folder);var agent=Select("AGENT",link==null?"Codex":link.Agent??"Codex","Codex","Claude Code");
            var session=Input("SESSION ID",link==null?"":link.Session);var preview=Input("VERCEL PREVIEW URL",link==null?"":link.Preview);
            var copy=Button(F("Copy {0}",s.Url),delegate{
                if(demo){Notice("Demo: URL copy simulated.");return;}
                VerifyLinkTarget(s);
                Clipboard.SetText(s.Url);Notice("Local URL copied.");
            },"Copy local server URL");copy.Margin=new Thickness(3,22,3,0);body.Children.Add(copy);
            var buttons=Columns(90,-1);var cancel=Button("Cancel",delegate{Navigate("detail");},"Back to server");cancel.Margin=new Thickness(0,0,8,0);Cell(buttons,cancel,0);
            var save=Button("Save links",delegate{
                if(demo){Navigate("detail");Notice("Demo: project links simulated.");return;}
                var item=new ProjectLink{Folder=folder.Text.Trim(),Port=s.Port,Agent=(string)agent.SelectedItem,Session=session.Text.Trim(),Preview=preview.Text.Trim()};
                item.Validate();
                if(!String.IsNullOrEmpty(s.Folder)&&!ProjectLink.SameFolder(s.Folder,item.Folder))
                    throw new ArgumentException("The folder must match this server's detected project folder.");
                store.SaveLink(item,preserveOmitted:false,verifyTarget:()=>VerifyLinkTarget(s));
                Navigate("detail");Notice("Project links saved.");
            },"Save project links");
            save.IsEnabled=linkError==null;
            Primary(save);Cell(buttons,save,1);footer.Children.Add(buttons);
        }
    }
}

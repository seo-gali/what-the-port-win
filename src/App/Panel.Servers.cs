using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace WhatThePort.App {
    public sealed partial class Panel {
        void Summary(bool cleanup){
            var body=Find<StackPanel>("Summary");
            var targets=cleanup?SelectedServers():null;
            long value=cleanup?targets.Sum(s=>s.Memory):current.ServerMemory;
            var heading=Columns(-1,-1);heading.Margin=new Thickness(3,1,3,8);
            var amount=new StackPanel{Orientation=Orientation.Horizontal};string[] parts=Format.Total(value).Split(' ');
            amount.Children.Add(Mono(parts[0],30,"#F5F5F7"));amount.Children.Add(new TextBlock{Text=" "+parts[1],FontFamily=mono,FontSize=12,Foreground=B("#9396A2"),VerticalAlignment=VerticalAlignment.Bottom,Margin=new Thickness(0,0,0,6)});
            Cell(heading,amount,0);var cpu=Text(cleanup?F("freed by stopping {0}",targets.Count):F("CPU (servers)  {0}",Format.Percent(current.Cpu)),11,"#A4A6AF");cpu.HorizontalAlignment=HorizontalAlignment.Right;Cell(heading,cpu,1);body.Children.Add(heading);
            var bar=new Grid{Height=6,Margin=new Thickness(3,0,3,8),ClipToBounds=true};double total=Math.Max(1,current.TotalMemory);double available=Math.Max(0,current.FreeMemory);double used=Math.Min(total-available,current.ServerMemory);double scale=current.ServerMemory>0?Math.Max(0,used)/current.ServerMemory:1;
            foreach(var s in current.Servers)Segment(bar,s.Memory*scale,Format.PortColor(s.Port));
            Segment(bar,Math.Max(0,total-available-used),"#454852");Segment(bar,available,"#2A2E37");body.Children.Add(bar);
            var legend=Columns(-1,-1,-1);
            legend.Margin=new Thickness(3,0,3,10);
            long other=Math.Max(0,current.TotalMemory-current.FreeMemory-current.ServerMemory);
            var labels=new[]{T("Servers"),T("Other"),T("Free")};
            var values=new[]{current.ServerMemory,other,current.FreeMemory};
            for(int i=0;i<values.Length;i++){
                string caption=i==0&&!cleanup?F(current.Servers.Count==1?"{0} server":"{0} servers",current.Servers.Count):labels[i]+" "+Format.Total(values[i]);
                var label=Text(caption,10,"#AABCC9",false);
                label.HorizontalAlignment=i==0?HorizontalAlignment.Left:i==1?HorizontalAlignment.Center:HorizontalAlignment.Right;
                Cell(legend,label,i);
            }
            legend.ToolTip=F("Resident working set; shared pages may appear in more than one process. System RAM: {0}",Format.Total(current.TotalMemory));
            body.Children.Add(legend);
            body.Children.Add(new Border{Height=1,Background=B("#2A3A47"),Margin=new Thickness(-16,0,-16,0)});
        }
        static void Segment(Grid bar,double value,string color){if(value<=0)return;bar.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(value,GridUnitType.Star)});var segment=new Border{Background=B(color),CornerRadius=new CornerRadius(1),Margin=new Thickness(0,0,1,0)};Cell(bar,segment,bar.ColumnDefinitions.Count-1);}
        void List(bool cleanup){
            title.Text=T(cleanup?"Clean up":"What the Port");
            if(current.TotalMemory>0||demo)Summary(cleanup);
            if(current.TotalMemory==0&&current.Error==null&&current.Servers.Count==0&&!demo){
                body.Children.Add(Text("Checking ports…",13,"#AABCC9"));
            }else if(current.Servers.Count==0){
                var empty=new StackPanel{Tag="empty-state",Margin=new Thickness(4,12,4,12)};
                empty.Children.Add(new TextBlock{Text=T(current.Error!=null?"Scan unavailable":settings.AllListeners?"No listening ports":"No servers match this filter"),FontSize=15,FontWeight=FontWeights.Medium,TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center});
                if(current.Error==null&&!settings.AllListeners){
                    var more=Button("Show all user listeners",delegate{settings.AllListeners=true;Task ignored=Refresh();Render();},"Include custom executables and other local apps");more.Margin=new Thickness(0,18,0,0);more.Content=new TextBlock{Text=T("Show all user listeners"),TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center};empty.Children.Add(more);
                }
                body.Children.Add(empty);
            }
            for(int i=0;i<current.Servers.Count;i++){Server s=current.Servers[i];int index=i;body.Children.Add(ServerRow(s,cleanup,index));}
            if(cleanup){
                CleanupActions();
            }else{
                var buttons=Columns(-1,36);int count=current.Servers.Count(s=>Policy.CleanupCandidate(s,settings,DateTime.UtcNow));
                var clean=Button(T("Clean up")+(count>0?"  "+count:""),EnterCleanup,"Select servers to stop (C)");Primary(clean);clean.Margin=new Thickness(0,0,8,0);clean.IsEnabled=CanEnterCleanup();Cell(buttons,clean,0);
                var gear=Button("\uE713",delegate{Navigate("settings");},"Settings (Ctrl+,)");gear.FontFamily=new FontFamily("Segoe MDL2 Assets");gear.Background=B("#263644");gear.FontSize=16;gear.Padding=new Thickness(0);Cell(buttons,gear,1);footer.Children.Add(buttons);
                if(!String.IsNullOrEmpty(stopDetails)){var results=Button("Stop result details",ShowStopDetails,"Stop result details");results.Margin=new Thickness(0,6,0,0);footer.Children.Add(results);}
            }
        }
        List<Server> SelectedServers(){
            return current.Servers.Where(s=>selected.Contains(s.Key)&&!s.Protected).ToList();
        }
        void CleanupActions(){
            var buttons=Columns(74,-1);
            var cancel=Button("Cancel",delegate{Navigate("list");},"Cancel cleanup");
            cancel.Margin=new Thickness(0,0,8,0);
            Cell(buttons,cancel,0);
            var targets=SelectedServers();
            if(targets.Count>0){
                string selection=String.Join("\n",targets.Select(s=>String.Join(", ",s.Ports.Select(p=>":"+p))+"  "+s.Name));
                var names=new TextBlock{Text=selection,TextWrapping=TextWrapping.Wrap,FontSize=11,LineHeight=16,Foreground=B("#DADCE4")};
                var review=new ScrollViewer{Tag="cleanup-review",Content=names,MaxHeight=48,Margin=new Thickness(3,0,3,4),
                    HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
                AutomationProperties.SetName(review,T("Selected servers"));
                review.ScrollChanged+=delegate{review.IsTabStop=review.ScrollableHeight>0;};
                footer.Children.Add(review);
                var warning=new TextBlock{Text=T("Stopping ends the selected process trees immediately."),TextWrapping=TextWrapping.Wrap,
                    FontSize=11,Foreground=B("#FFCF83"),Margin=new Thickness(3,0,3,8)};
                footer.Children.Add(warning);
            }
            string format=targets.Count==1?"Stop {0} server":"Stop {0} servers";
            var stop=Button(F(format,targets.Count),
                async delegate{await StopServers(targets,false);},"Stop selected server process trees");
            stop.Padding=new Thickness(3,7,3,7);
            stop.Background=B("#B63740");
            stop.IsEnabled=targets.Count>0&&!acting&&current.Error==null;
            Cell(buttons,stop,1);
            footer.Children.Add(buttons);
        }
        void SelectServer(Server server,bool chosen){
            if(chosen)selected.Add(server.Key);
            else selected.Remove(server.Key);
            Find<StackPanel>("Summary").Children.Clear();
            footer.Children.Clear();
            Summary(true);
            CleanupActions();
        }
        UIElement ServerRow(Server s,bool cleanup,int index){
            var row=Columns(26,59,-1,38,62);row.Margin=new Thickness(0,0,0,1);row.Tag="row-"+s.Key;
            row.ColumnDefinitions[0].SetResourceReference(ColumnDefinition.WidthProperty,"MarkerWidth");row.ColumnDefinitions[3].SetResourceReference(ColumnDefinition.WidthProperty,"SparkWidth");
            row.RowDefinitions.Add(new RowDefinition{Height=new GridLength(9)});
            row.RowDefinitions.Add(new RowDefinition{Height=new GridLength(21)});
            row.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto,MinHeight=17});
            row.RowDefinitions.Add(new RowDefinition{Height=new GridLength(s.Clients.Count>0?21:9)});
            if(cleanup){var check=new CheckBox{Height=30,HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Center,IsChecked=selected.Contains(s.Key),IsEnabled=!s.Protected,ToolTip=null};check.SetResourceReference(FrameworkElement.WidthProperty,"ControlHitSize");ToolTipService.SetShowOnDisabled(check,true);check.Tag="select-"+s.Key;AutomationProperties.SetName(check,F("Select server {0}",s.Port)+(s.Protected?" · "+Protection(s):""));AutomationProperties.SetHelpText(check,s.Protected?Protection(s):T("Stop selected server process trees"));check.Click+=delegate{SelectServer(s,check.IsChecked==true);};Cell(row,check,0);}
            else if(s.Protected){var shield=Text("◇",14,"#A4A6AF");shield.Margin=new Thickness(4,0,0,0);AutomationProperties.SetName(shield,Protection(s));Cell(row,shield,0);}
            var port=Mono(":"+s.Port,13,Format.PortColor(s.Port));port.FontWeight=FontWeights.Medium;port.Margin=new Thickness(0,0,3,0);Cell(row,port,1);
            var name=Text(s.Name,13,"#F5F5F7",false);name.FontWeight=FontWeights.Medium;name.Margin=new Thickness(0,0,5,0);Cell(row,name,2);
            string state=State(s);
            var meta=Text(state,10,s.Warning==null?"#A4A6AF":"#FFB224");meta.TextWrapping=TextWrapping.Wrap;meta.TextTrimming=TextTrimming.None;AutomationProperties.SetHelpText(meta,s.Protected?Protection(s):state);Cell(row,meta,2);
            var chart=new Chart{Tag="chart-spark-"+s.Key,Samples=s.History,Spark=true,Margin=new Thickness(0,0,6,0),VerticalAlignment=VerticalAlignment.Center,Stroke=(Color)ColorConverter.ConvertFromString(s.Warning==null?Format.PortColor(s.Port):"#FFB224")};Cell(row,chart,3);
            var memory=Mono(Format.Bytes(s.Memory),11,s.Warning==null?"#DADCE4":"#FFB224");memory.HorizontalAlignment=HorizontalAlignment.Right;memory.Margin=new Thickness(0,0,2,0);Cell(row,memory,4);
            foreach(UIElement element in row.Children){Grid.SetRow(element,1);}Grid.SetRow(meta,2);
            Grid.SetColumnSpan(meta,3);
            chart.SetResourceReference(Grid.ColumnProperty,"SparkColumn");
            chart.SetResourceReference(Grid.RowProperty,"SparkRow");
            chart.SetResourceReference(FrameworkElement.HeightProperty,"SparkHeight");
            if(s.Clients.Count>0){var clients=Text(F("Connected: {0}",String.Join(", ",s.Clients.Select(ClientName).Distinct())),10,"#7DDBE0",false);Cell(row,clients,2);Grid.SetRow(clients,3);Grid.SetColumnSpan(clients,3);AutomationProperties.SetName(clients,clients.Text);}
            if(cleanup){
                var check=row.Children.OfType<CheckBox>().Single();
                var container=new Border{Padding=new Thickness(4,1,4,1),CornerRadius=new CornerRadius(7),Child=row};
                Action highlight=delegate{container.Background=check.IsChecked==true?B("#1936D6C8"):Brushes.Transparent;};
                check.Checked+=delegate{highlight();};
                check.Unchecked+=delegate{highlight();};
                highlight();
                return container;
            }
            var button=Button("",delegate{rowIndex=index;detailKey=s.Key;Navigate("detail");},F("{0} · port {1} · {2} · {3}",s.Name,s.Port,Format.Bytes(s.Memory),state));button.Content=row;button.Padding=new Thickness(3,0,3,0);button.HorizontalContentAlignment=HorizontalAlignment.Stretch;button.Background=Brushes.Transparent;button.Tag="server-"+s.Key;AutomationProperties.SetHelpText(button,s.Protected?Protection(s):state);
            button.ToolTip=null;button.GotKeyboardFocus+=delegate{rowIndex=index;};
            return button;
        }
        ProjectLink ReadProjectLink(Server server,out string error){
            error=null;
            var link=demo?Demo.LinkFor(server):store.LinkFor(server,out error);
            if(error!=null){
                var warning=new TextBlock{Text=T(error),TextWrapping=TextWrapping.Wrap,FontSize=12,
                    Foreground=B("#FFCF83"),Margin=new Thickness(3,4,3,10)};
                AutomationProperties.SetLiveSetting(warning,AutomationLiveSetting.Polite);
                body.Children.Add(warning);
            }
            return link;
        }
        Server CurrentServer(){return current.Servers.FirstOrDefault(s=>s.Key==detailKey);}
        void Detail(){
            Server s=CurrentServer();
            title.Text=s.Name;
            var top=Columns(-1,34);top.Margin=new Thickness(3,3,3,0);
            var identity=new StackPanel();identity.Children.Add(Mono(":"+s.Port,29,Format.PortColor(s.Port)));identity.Children.Add(Text(F("Running for {0}",strings.Duration(DateTime.UtcNow-s.Started)),11,"#A4A6AF"));Cell(top,identity,0);
            var stop=Button("■",delegate{ConfirmStop(s);},s.Protected?"Protected server":"Stop server");stop.Background=B("#3B2528");stop.Foreground=B("#FF6961");stop.Padding=new Thickness(0);stop.Height=34;stop.VerticalAlignment=VerticalAlignment.Center;stop.IsEnabled=!s.Protected&&!acting&&current.Error==null;Cell(top,stop,1);body.Children.Add(top);Rule();
            if(s.Protected){
                ToolTipService.SetShowOnDisabled(stop,true);stop.ToolTip=Protection(s);AutomationProperties.SetHelpText(stop,Protection(s));
                var explanation=new StackPanel();var heading=Text(s.CanForceStop?"Protected · manual stop only":"Protected process",12,"#FFCF83");heading.FontWeight=FontWeights.Medium;explanation.Children.Add(heading);
                explanation.Children.Add(new TextBlock{Text=ToolTipTextConverter.Sentences(Protection(s)),FontSize=12,Foreground=B("#DADCE4"),TextWrapping=TextWrapping.Wrap,LineHeight=18,Margin=new Thickness(0,6,0,0)});
                if(s.CanForceStop){var force=Button("Force stop…",delegate{ConfirmForceStop(s);},"Force stop protected listener");force.IsEnabled=!acting&&current.Error==null;force.HorizontalAlignment=HorizontalAlignment.Left;force.Background=B("#71343B");force.Margin=new Thickness(0,10,0,0);explanation.Children.Add(force);}
                body.Children.Add(new Border{Tag="protection-reason",Background=B("#2C2C2D"),BorderBrush=B("#5C5140"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(7),Padding=new Thickness(12,10,12,10),Margin=new Thickness(3,0,3,12),Child=explanation});
            }
            string linkError;
            var link=ReadProjectLink(s,out linkError);
            Property("Started via",s.Agent??s.Processes.First().Name,null);
            Property("Session",link!=null&&!String.IsNullOrEmpty(link.Session)?link.Agent+" · "+link.Session:T(linkError==null?"Not linked":"Link unavailable"),delegate{Navigate("links");});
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
            body.Children.Add(new Chart{UiLanguage=settings.Language,Tag="chart-memory",Samples=s.History,Threshold=settings.MemoryGB*Format.GB,Height=115,Stroke=(Color)ColorConverter.ConvertFromString(s.Warning==null?"#8CE5DB":"#FFB224")});
            MetricTitle("CPU",Format.Percent(s.Cpu),"#F5F5F7");body.Children.Add(new Chart{UiLanguage=settings.Language,Tag="chart-cpu",Samples=s.History,Cpu=true,Height=115,Stroke=(Color)ColorConverter.ConvertFromString(Format.PortColor(s.Port))});
            Rule();
            bool hasSession=link!=null&&!String.IsNullOrEmpty(link.Session),hasPreview=link!=null&&!String.IsNullOrEmpty(link.Preview);
            var actions=Columns(-1,40,hasSession?40:0,hasPreview?40:0,64);var open=Button(F("Open\n:{0}",s.Port),delegate{RunAction("open");},"Open local server (O)");open.Content=new TextBlock{Text=F("Open\n:{0}",s.Port),TextAlignment=TextAlignment.Center};open.Padding=new Thickness(4,7,4,7);Primary(open);open.Margin=new Thickness(0,0,6,0);Cell(actions,open,0);
            string[] keys={"terminal","session","preview"},labels={">_","A","↗"},tips={"Open project in terminal (T)","Resume linked agent session (A)","Open Vercel preview (V)"};
            for(int i=0;i<3;i++){if(i==1&&!hasSession||i==2&&!hasPreview)continue;string action=keys[i];var b=Button(labels[i],delegate{RunAction(action);},tips[i]);b.Padding=new Thickness(0);b.Margin=new Thickness(2,0,0,0);Cell(actions,b,i+1);}
            var links=Button("Links",delegate{Navigate("links");},"Manage project links and copy local URL");links.ToolTip=null;links.Padding=new Thickness(0);links.Margin=new Thickness(2,0,0,0);Cell(actions,links,4);footer.Children.Add(actions);
        }
        void MetricTitle(string label,string value,string color){
            var row=Columns(-1,-1);
            row.Margin=new Thickness(3,6,3,4);
            var heading=Text(label,12,"#BCCEDB");
            heading.FontWeight=FontWeights.Medium;
            Cell(row,heading,0);
            var number=Mono(value,14,color);
            number.HorizontalAlignment=HorizontalAlignment.Right;
            Cell(row,number,1);
            body.Children.Add(row);
        }
        void Property(string key,string value,Action action){
            var row=Columns(82,-1);
            row.Margin=new Thickness(3,3,3,3);
            var label=Text(key,11,"#AABCC9");
            label.TextWrapping=TextWrapping.Wrap;
            label.Margin=new Thickness(0,0,6,0);
            Cell(row,label,0);
            var text=Text(value,12,action==null?"#DADCE4":"#99DFEF",false);
            text.TextWrapping=TextWrapping.Wrap;
            if(action==null)Cell(row,text,1);
            else{
                var button=Button(value,action,value);
                button.Tag="property-"+key;
                button.HorizontalContentAlignment=HorizontalAlignment.Left;
                button.Background=Brushes.Transparent;
                button.MinHeight=24;
                button.Padding=new Thickness(0);
                button.Content=text;
                Cell(row,button,1);
            }
            body.Children.Add(row);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;

namespace WhatThePort {
    public static class ProcessControl {
        public delegate bool StopNode(ProcessNode node,out string error);
        public static bool SameStopTarget(Server selected,Server live,bool force) {
            if(selected==null || live==null || String.IsNullOrEmpty(selected.Key) || selected.Key!=live.Key ||
               selected.Port!=live.Port || !selected.Ports.SequenceEqual(live.Ports))return false;
            if(force)return selected.CanForceStop && live.CanForceStop;
            if(selected.Protected || live.Protected || !selected.ObservationComplete || !live.ObservationComplete)return false;
            var identities=new HashSet<string>(selected.Processes.Select(p=>p.Identity));
            return identities.Count>0 && identities.SetEquals(live.Processes.Select(p=>p.Identity));
        }
        [Obsolete("Use StopDetailed and distinguish listener exit from child failures.")]
        public static List<string> Stop(Server server) {
            return StopDetailed(server,Native.Stop).Errors;
        }
        public static StopResult StopDetailed(Server server,StopNode stop) {
            return StopDetailed(server,stop,false);
        }
        public static StopResult ForceStopDetailed(Server server,StopNode stop) {
            return StopDetailed(server,stop,true);
        }
        static StopResult StopDetailed(Server server,StopNode stop,bool force) {
            var result=new StopResult{Port=server.Port};
            if (force?(!server.Protected||!server.CanForceStop):server.Protected) {result.Errors.Add("This server is protected.");return result;}
            if (!Policy.IsFresh(server.SampledAt,DateTime.UtcNow,30)) {result.Errors.Add("Server data is stale. Refresh before stopping.");return result;}
            var nodes=server.Processes.OrderBy(p=>p.Depth).ToList();
            if(nodes.Count==0 || nodes[0].Depth!=0){result.Errors.Add("Server identity unavailable. Refresh before stopping.");return result;}
            if(force?Policy.IsCriticalName(nodes[0].Name):Policy.IsProtectedName(nodes[0].Name)){result.Errors.Add("This server is protected.");return result;}
            if(force)nodes=nodes.Take(1).ToList();
            // A root failure cancels descendant stops. A later failure cannot undo a successful root stop.
            foreach(var node in nodes){
                string error;
                if(force?Policy.IsCriticalName(node.Name):Policy.IsProtectedName(node.Name)){result.Skipped++;continue;}
                if(stop(node,out error)){result.Stopped++;if(node.Depth==0)result.ListenerStopped=true;}
                else {result.Errors.Add(node.Name+" ("+node.Pid+"): "+error);if(node.Depth==0)break;}
            }
            return result;
        }
    }
    public sealed class StopResult {
        public int Port,Stopped,Skipped;
        public bool ListenerStopped;
        public List<string> Errors=new List<string>();
    }
}

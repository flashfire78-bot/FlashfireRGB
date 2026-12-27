using System.Net.Sockets;

namespace FlashfireRGB;
internal sealed record RestoreOutcome(int ColorsSent,int ZonesRequested,int ZonesVerified,int Skipped,bool Stable,bool Cancelled);
internal static class StartupRestore
{
    // No service, filesystem, clock or real port dependencies in the restore decision.
    // The service supplies its verified loopback connection factory and cancellation guard.
    internal static RestoreOutcome Run(LightingState data,Func<Protocol> connect,Func<bool> competing,CancellationToken cancel,int delayMs=2000)
    {
        data.Validate();if(delayMs<0||delayMs>2000)throw new ArgumentOutOfRangeException(nameof(delayMs));
        int sent=0,resized=0,verified=0,skipped=0,stable=0;
        RestoreOutcome Outcome(bool stopped=false)=>new(sent,resized,verified,skipped,stable>=2,stopped);
        bool Stopping()=>cancel.IsCancellationRequested||competing();
        bool Wait()=>cancel.WaitHandle.WaitOne(delayMs);
        if(data.Colors.Count==0&&data.Zones.Count==0)return Outcome();
        string previous="";
        for(int attempt=0;attempt<18&&!Stopping();attempt++){
            try{using var p=connect();var inventory=p.List();var fingerprint=string.Join("|",inventory.Select(d=>d.Key).Order(StringComparer.Ordinal));stable=fingerprint.Length>0&&fingerprint==previous?stable+1:0;previous=fingerprint;if(stable>=2)break;}
            catch(IOException){}catch(SocketException){}catch(OperationCanceledException){}
            if(Wait())return Outcome(true);
        }
        if(Stopping()||stable<2)return Outcome(Stopping());
        foreach(var saved in data.Zones){
            if(Stopping())return Outcome(true);
            try{
                bool changed=false;
                using(var p=connect()){
                    var matches=p.List().Where(x=>x.HardwareKey==saved.HardwareKey).ToArray();
                    if(matches.Length!=1||saved.Index>=matches[0].Zones.Length){skipped++;continue;}
                    var d=matches[0];var z=d.Zones[saved.Index];
                    if(z.Name!=saved.Name||!z.CanResize||saved.Count<z.Min||(uint)saved.Count>d.MaxZoneSize(saved.Index)){skipped++;continue;}
                    if(z.Count!=saved.Count){if(Stopping())return Outcome(true);p.ResizeZone(d.Key,saved.Index,saved.Count);resized++;changed=true;}
                    else verified++;
                }
                if(changed){
                    if(Wait()||Stopping())return Outcome(true);
                    using var check=connect();var matches=check.List().Where(x=>x.HardwareKey==saved.HardwareKey).ToArray();
                    if(matches.Length==1&&saved.Index<matches[0].Zones.Length&&matches[0].Zones[saved.Index].Name==saved.Name&&matches[0].Zones[saved.Index].Count==saved.Count)verified++;
                    else skipped++;
                }
            }catch(Exception){skipped++;}
        }
        foreach(var color in data.OrderedColors()){
            if(Stopping())return Outcome(true);
            try{using var p=connect();if(LightingState.MatchColor(p.List(),color)==null){skipped++;continue;}if(Stopping())return Outcome(true);var results=p.Apply([color.Request]);if(results.Length==1&&results[0].Sent)sent++;else skipped++;}
            catch(Exception){skipped++;}
        }
        return Outcome();
    }
}

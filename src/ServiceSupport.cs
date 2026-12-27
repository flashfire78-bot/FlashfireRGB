using Microsoft.Win32;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text.Json;

namespace FlashfireRGB;

internal static class ServiceSupport
{
    internal const string Name="FlashfireRGB";
    private const string ManifestHash="765c4edcaabd6a7edd7f42dd5556877e677a587cbd1d27b8ccf964ccfc070ae3";
    private const string Marker="FlashfireRGB service installation v1";
    internal static bool IsAdministrator(){using var id=WindowsIdentity.GetCurrent();return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);}
    internal static string FindHome(string baseDir)
    {
        var direct=Path.TrimEndingDirectorySeparator(Path.GetFullPath(baseDir));
        if(Directory.Exists(Path.Combine(direct,"backend"))||Directory.Exists(Path.Combine(direct,"config")))return direct;
        return Path.GetFullPath(Path.Combine(direct,".."));
    }
    private static string ProgramRoot=>Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
    private static bool Reparse(string p)=>File.Exists(p)||Directory.Exists(p)?(File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0:false;
    private static string SafeChild(string root,string name)
    {
        if(Path.IsPathRooted(name)||name.Contains(':')||name.Split('/','\\').Any(x=>x is "" or "." or ".."))throw new InvalidDataException("Unsafe package path.");
        var p=Path.GetFullPath(Path.Combine(root,name));if(!p.StartsWith(Path.GetFullPath(root)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Package path escaped root.");
        return p;
    }
    private static void VerifyNoReparse(string path,string root){
        var current=Path.GetFullPath(path);var stop=Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        while(true){if(Reparse(current))throw new IOException("Reparse point is not allowed in service installation.");if(current.Equals(stop,StringComparison.OrdinalIgnoreCase))break;current=Path.GetDirectoryName(current)??throw new IOException("Path escaped root.");}
    }
    private static string Hash(string p){using var f=File.OpenRead(p);return Convert.ToHexString(SHA256.HashData(f)).ToLowerInvariant();}
    private static Dictionary<string,string> ValidateBackend(string home)
    {
        var manifest=Path.Combine(home,"config","backend-manifest.json");
        VerifyNoReparse(manifest,home);
        if(!File.Exists(manifest)||Hash(manifest)!=ManifestHash)throw new InvalidDataException("Use the official complete FlashfireRGB package; the backend manifest is missing or altered.");
        using var json=JsonDocument.Parse(File.ReadAllText(manifest));var files=json.RootElement.GetProperty("files").EnumerateObject().ToDictionary(x=>x.Name,x=>x.Value.GetString()!,StringComparer.Ordinal);
        var root=Path.Combine(home,"backend","OpenRGB Windows 64-bit");
        if(files.Count!=22||!files.ContainsKey("OpenRGB.exe"))throw new InvalidDataException("Invalid backend manifest.");
        foreach(var f in files){var p=SafeChild(root,f.Key);VerifyNoReparse(p,home);if(!File.Exists(p)||Hash(p)!=f.Value)throw new InvalidDataException("Backend file is missing or altered: "+f.Key);}
        return files;
    }
    private static DirectorySecurity ProtectedAcl()
    {
        var s=new DirectorySecurity();s.SetAccessRuleProtection(true,false);
        var inherit=InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit;
        foreach(var sid in new[]{WellKnownSidType.LocalSystemSid,WellKnownSidType.BuiltinAdministratorsSid})s.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(sid,null),FileSystemRights.FullControl,inherit,PropagationFlags.None,AccessControlType.Allow));
        s.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid,null),FileSystemRights.ReadAndExecute,inherit,PropagationFlags.None,AccessControlType.Allow));return s;
    }
    private static void ProtectRoot(string root){
        if(Directory.Exists(root)||File.Exists(root))throw new IOException("Protected installation folder already exists.");
        var dir=new DirectoryInfo(root);dir.Create(ProtectedAcl());if(Reparse(root))throw new IOException("Service folder is a reparse point.");
    }
    private static void CopyFile(string src,string dst){Directory.CreateDirectory(Path.GetDirectoryName(dst)!);File.Copy(src,dst,false);}
    private static string? RegisteredCommand(){
        using var k=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\"+Name,false);return k?.GetValue("ImagePath") as string;
    }
    private static string? RegisteredRoot(){
        var cmd=RegisteredCommand();if(cmd is null)return null;const string suffix="\" --service";
        if(!cmd.StartsWith('"')||!cmd.EndsWith(suffix,StringComparison.Ordinal))throw new InvalidOperationException("A different service uses the FlashfireRGB name; no change made.");
        var exe=Path.GetFullPath(cmd[1..^suffix.Length]);var root=Path.GetDirectoryName(exe)!;
        if(!Path.GetFileName(exe).Equals("FlashfireRGB.exe",StringComparison.OrdinalIgnoreCase)||!root.StartsWith(ProgramRoot+Path.DirectorySeparatorChar+"FlashfireRGB-",StringComparison.OrdinalIgnoreCase)||!string.Equals(Path.GetDirectoryName(root),ProgramRoot,StringComparison.OrdinalIgnoreCase)||Reparse(root)||!File.Exists(Path.Combine(root,"service-marker.txt"))||File.ReadAllText(Path.Combine(root,"service-marker.txt"))!=Marker)throw new InvalidOperationException("Unrecognized FlashfireRGB service installation.");
        return root;
    }
    internal static string State(){
        try{if(RegisteredRoot() is null)return "not installed";using var c=new ServiceController(Name);return c.Status.ToString();}
        catch{return "unrecognized";}
    }
    internal static string LightingPath(string home){
        var registered=RegisteredRoot();
        if(registered!=null){using var c=new ServiceController(Name);if(c.Status==ServiceControllerStatus.Running)return Path.Combine(registered,"backend-config","lighting.json");}
        return Path.Combine(home,"backend-config","lighting.json");
    }
    internal static bool RestoreActive(){var root=RegisteredRoot();if(root is null)return false;using var c=new ServiceController(Name);return c.Status==ServiceControllerStatus.Running&&File.Exists(Path.Combine(root,"backend-config","startup-restore-active"));}
    internal static void SaveAssignments(string home,Action<LightingState> update){
        var p=LightingPath(home);var data=LightingState.Load(p);update(data);data.Save(p);
        var local=Path.Combine(home,"backend-config","lighting.json");
        if(!p.Equals(local,StringComparison.OrdinalIgnoreCase)){
            // Keep this user's portable copy synchronized with explicit assignments so
            // removing/reinstalling the service will not discard them.
            data.Save(local);
        }
    }
    internal static bool Competing()=>Process.GetProcessesByName("SignalRgb").Length>0||Process.GetProcessesByName("SignalRgbLauncher").Length>0;
    private static bool Listener(){using var c=new TcpClient();try{return c.ConnectAsync(IPAddress.Loopback,Protocol.Port).Wait(TimeSpan.FromMilliseconds(500))&&c.Connected;}catch{return false;}}
    private static void Sc(params string[] args){
        var p=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"sc.exe")){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};foreach(var a in args)p.ArgumentList.Add(a);
        using var proc=Process.Start(p)??throw new IOException("Could not start Windows Service Control.");var output=proc.StandardOutput.ReadToEnd();var error=proc.StandardError.ReadToEnd();if(!proc.WaitForExit(15000)){proc.Kill();throw new System.TimeoutException("Service control timed out.");}if(proc.ExitCode!=0)throw new IOException($"Service control failed ({proc.ExitCode}): {output} {error}");
    }
    internal static void Install(string home)
    {
        if(!IsAdministrator())throw new UnauthorizedAccessException("Run FlashfireRGB as Administrator.");
        if(RegisteredCommand()!=null)throw new InvalidOperationException("A FlashfireRGB service is already registered.");
        if(Competing()||Process.GetProcessesByName("OpenRGB").Length>0||Listener())throw new InvalidOperationException("Close SignalRGB and stop existing OpenRGB before installation.");
        var exe=Environment.ProcessPath??throw new IOException("Executable unavailable.");
        if(!Path.GetFileName(exe).Equals("FlashfireRGB.exe",StringComparison.OrdinalIgnoreCase)||new FileInfo(exe).Length<10000000)throw new InvalidOperationException("Service installation requires the packaged self-contained FlashfireRGB.exe.");
        var files=ValidateBackend(home);
        // Unique protected directory; never execute a service from Downloads or another user-writable path.
        var root=Path.Combine(ProgramRoot,"FlashfireRGB-"+Guid.NewGuid().ToString("N"));ProtectRoot(root);
        File.WriteAllText(Path.Combine(root,"service-marker.txt"),Marker);
        var installed=Path.Combine(root,"FlashfireRGB.exe");CopyFile(exe,installed);if(Hash(exe)!=Hash(installed))throw new IOException("Service executable copy failed verification.");
        foreach(var f in files){var src=SafeChild(Path.Combine(home,"backend","OpenRGB Windows 64-bit"),f.Key);var dst=SafeChild(Path.Combine(root,"backend","OpenRGB Windows 64-bit"),f.Key);CopyFile(src,dst);if(Hash(dst)!=f.Value)throw new IOException("Backend copy verification failed.");}
        CopyFile(Path.Combine(home,"config","backend-manifest.json"),Path.Combine(root,"config","backend-manifest.json"));
        var config=Path.Combine(home,"config","tested-detectors.json");if(!File.Exists(config))throw new IOException("Package detector profile missing.");
        using(var j=JsonDocument.Parse(File.ReadAllText(config))){
            var values=j.RootElement.GetProperty("Detectors").GetProperty("detectors");
            if(values.EnumerateObject().Any(x=>x.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False)))throw new InvalidDataException("Only Boolean detector values may be installed.");
            var data=values.EnumerateObject().ToDictionary(x=>x.Name,x=>x.Value.GetBoolean(),StringComparer.Ordinal);
            Directory.CreateDirectory(Path.Combine(root,"backend-config"));
            File.WriteAllText(Path.Combine(root,"backend-config","OpenRGB.json"),JsonSerializer.Serialize(new{Detectors=new{detectors=data}},new JsonSerializerOptions{WriteIndented=true}));
        }
        var previous=Path.Combine(home,"backend-config","lighting.json");
        if(File.Exists(previous))LightingState.Load(previous).Save(Path.Combine(root,"backend-config","lighting.json"));
        bool registered=false;
        try{
            Sc("create",Name,"binPath=", "\""+installed+"\" --service","start=","auto","obj=","LocalSystem","DisplayName=","FlashfireRGB Lighting Backend");registered=true;
            using var svc=new ServiceController(Name);svc.Start();svc.WaitForStatus(ServiceControllerStatus.Running,TimeSpan.FromSeconds(20));
        }catch{if(registered){try{Remove();}catch{}}throw;}
    }
    internal static void StartRegistered(){
        if(!IsAdministrator()||RegisteredRoot() is null)throw new InvalidOperationException("No verified installed service.");
        if(Competing())throw new InvalidOperationException("Close SignalRGB before starting service.");
        using var svc=new ServiceController(Name);
        if(svc.Status==ServiceControllerStatus.Running){if(Listener())return;svc.Stop();svc.WaitForStatus(ServiceControllerStatus.Stopped,TimeSpan.FromSeconds(25));}
        if(svc.Status==ServiceControllerStatus.Stopped){svc.Start();svc.WaitForStatus(ServiceControllerStatus.Running,TimeSpan.FromSeconds(25));}
    }
    internal static void Remove(){
        if(!IsAdministrator())throw new UnauthorizedAccessException("Run FlashfireRGB as Administrator.");
        if(RegisteredRoot() is null)return;
        using(var svc=new ServiceController(Name)){if(svc.Status!=ServiceControllerStatus.Stopped){if(svc.CanStop)svc.Stop();svc.WaitForStatus(ServiceControllerStatus.Stopped,TimeSpan.FromSeconds(25));}}
        Sc("delete",Name);
    }
    internal static Process LaunchServiceBackend(string root)
    {
        ValidateBackend(root);
        var exe=Path.Combine(root,"backend","OpenRGB Windows 64-bit","OpenRGB.exe");var cfg=Path.Combine(root,"backend-config");
        if(Competing()||Process.GetProcessesByName("OpenRGB").Length>0||Listener())throw new InvalidOperationException("Competing RGB controller or SDK listener exists.");
        var psi=new ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Path.GetDirectoryName(exe)!};
        foreach(var a in new[]{"--server","--server-host","127.0.0.1","--server-port","6742","--noautoconnect","--config",cfg})psi.ArgumentList.Add(a);
        return Process.Start(psi)??throw new IOException("OpenRGB startup failed.");
    }
    internal static void RestoreLighting(string root,CancellationToken cancel){
        var path=Path.Combine(root,"backend-config","lighting.json");var log=Path.Combine(root,"backend-config","startup-restore.log");
        try{
            var data=LightingState.Load(path);
            if(data.Colors.Count==0&&data.Zones.Count==0){File.WriteAllText(log,"No saved lighting assignments.");return;}
            var r=StartupRestore.Run(data,()=>Protocol.Connect(),Competing,cancel);
            File.WriteAllText(log,$"Startup restore: {r.ColorsSent} color commands sent; {r.ZonesVerified} zone counts verified; {r.ZonesRequested} resize requests; {r.Skipped} skipped/refused. Stable inventory: {r.Stable}. Cancelled: {r.Cancelled}. Transport is not physical confirmation.");
        }catch(Exception){try{File.WriteAllText(log,"Startup restore refused: saved config invalid or unavailable.");}catch{}}finally{try{File.Delete(Path.Combine(root,"backend-config","startup-restore-active"));}catch{}}
    }
    internal static int Probe(){
        try{var t=Path.Combine(Path.GetTempPath(),"synthetic-flashfirergb");
            if(SafeChild(t,"platforms/qwindows.dll")!=Path.Combine(t,"platforms","qwindows.dll"))return 1;
            try{SafeChild(t,"../evil.dll");return 1;}catch(InvalidDataException){}
            var acl=ProtectedAcl();if(!acl.AreAccessRulesProtected)return 1;
            if(acl.GetAccessRules(true,false,typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().Single(x=>x.IdentityReference.Value=="S-1-5-32-545").FileSystemRights.HasFlag(FileSystemRights.WriteData))return 1;
            return 0;
        }catch{return 1;}
    }
}

internal sealed class LightingService:ServiceBase
{
    private Process? backend;private System.Threading.Timer? monitor;private readonly object gate=new();private bool stopping;private CancellationTokenSource? restore;
    public LightingService(){ServiceName=ServiceSupport.Name;CanStop=true;CanShutdown=true;AutoLog=true;}
    protected override void OnStart(string[] args){
        lock(gate){stopping=false;backend=ServiceSupport.LaunchServiceBackend(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));monitor=new System.Threading.Timer(_=>CheckCompetition(),null,TimeSpan.FromSeconds(3),TimeSpan.FromSeconds(3));restore=new CancellationTokenSource();var token=restore.Token;var root=AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);File.WriteAllText(Path.Combine(root,"backend-config","startup-restore-active"),"Restoring saved lighting");_ = Task.Run(()=>ServiceSupport.RestoreLighting(root,token));}
    }
    private void CheckCompetition(){bool mustStop=false;lock(gate){if(stopping)return;if(ServiceSupport.Competing()||(backend?.HasExited??true)){StopOwned();stopping=true;mustStop=true;}}if(mustStop)ThreadPool.QueueUserWorkItem(_=>Stop());}
    private void StopOwned(){if(backend!=null){try{if(!backend.HasExited){backend.Kill();backend.WaitForExit(5000);}}catch(InvalidOperationException){}finally{backend.Dispose();backend=null;}}}
    protected override void OnStop(){lock(gate){stopping=true;restore?.Cancel();monitor?.Dispose();monitor=null;StopOwned();try{File.Delete(Path.Combine(AppContext.BaseDirectory,"backend-config","startup-restore-active"));}catch{}}}
    protected override void OnShutdown()=>OnStop();
}

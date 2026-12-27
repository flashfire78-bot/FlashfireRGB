using System.Text.Json;
using System.Text.Json.Serialization;

namespace FlashfireRGB;

internal sealed record SavedColor(string Key,string HardwareKey,int? Zone,byte R,byte G,byte B,int Brightness)
{
    [JsonIgnore] public ApplyRequest Request=>new(Key,Zone,new(R,G,B),Brightness);
}
internal sealed record SavedZone(string HardwareKey,int Index,string Name,int Count);
internal sealed class LightingState
{
    public int Version {get;init;}=1;
    public List<SavedColor> Colors {get;init;}=[];
    public List<SavedZone> Zones {get;init;}=[];
    private static bool KeyValid(string? k)=>k is {Length:64}&&k.All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F');
    internal void Validate(){
        if(Version!=1||Colors is null||Zones is null||Colors.Count>4096||Zones.Count>4096)throw new InvalidDataException("Invalid lighting state.");
        if(Colors.Any(c=>c is null||!KeyValid(c.Key)||!KeyValid(c.HardwareKey)||c.Zone is <0 or >=4096||c.Brightness is <0 or >100)||Zones.Any(z=>z is null||!KeyValid(z.HardwareKey)||z.Index is <0 or >=4096||string.IsNullOrWhiteSpace(z.Name)||z.Name.Length>256||z.Name.Any(char.IsControl)||z.Count is <0 or >ushort.MaxValue))throw new InvalidDataException("Invalid saved lighting entry.");
        if(Colors.Select(c=>(c.HardwareKey,c.Zone)).Distinct().Count()!=Colors.Count||Zones.Select(z=>(z.HardwareKey,z.Index)).Distinct().Count()!=Zones.Count)throw new InvalidDataException("Duplicate saved lighting assignment.");
    }
    internal static LightingState Load(string path){
        if(!File.Exists(path))return new();
        var f=new FileInfo(path);if(f.Length>2*1024*1024||f.Attributes.HasFlag(FileAttributes.ReparsePoint))throw new InvalidDataException("Invalid lighting state file.");
        var st=JsonSerializer.Deserialize<LightingState>(File.ReadAllText(path),new JsonSerializerOptions{UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow})??throw new InvalidDataException("Invalid lighting state.");
        st.Validate();return st;
    }
    internal void Save(string path){
        Validate();var dir=Path.GetDirectoryName(path)??throw new InvalidDataException("Invalid config directory.");Directory.CreateDirectory(dir);
        if(File.Exists(path)&&File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))throw new InvalidDataException("Lighting state file cannot be a link.");
        var tmp=Path.Combine(dir,"lighting-"+Guid.NewGuid().ToString("N")+".tmp");
        try{File.WriteAllText(tmp,JsonSerializer.Serialize(this,new JsonSerializerOptions{WriteIndented=true}));File.Move(tmp,path,true);}
        finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
    internal void RecordColor(Device d,ApplyRequest request){
        if(d.Key!=request.Key||!KeyValid(d.Key)||!KeyValid(d.HardwareKey)||request.Brightness is <0 or >100||request.Zone is int i&&(i<0||i>=d.Zones.Length||d.Zones[i].Count==0))throw new InvalidDataException("Incomplete color assignment identity.");
        // Whole-controller Apply replaces earlier overrides. A zone-only change replaces
        // only that zone, preserving the earlier whole-controller base and other zones.
        Colors.RemoveAll(c=>c.HardwareKey==d.HardwareKey&&(c.Key!=d.Key||request.Zone is null||c.Zone==request.Zone));
        Colors.Add(new(d.Key,d.HardwareKey,request.Zone,request.Color.R,request.Color.G,request.Color.B,request.Brightness));Validate();
    }
    internal void RecordZone(Device d,int index,int count){
        if(!KeyValid(d.HardwareKey)||index<0||index>=d.Zones.Length||!d.Zones[index].CanResize||count!=d.Zones[index].Count||count<0||(uint)count>d.MaxZoneSize(index))throw new InvalidDataException("Zone configuration was not verified.");
        Zones.RemoveAll(z=>z.HardwareKey==d.HardwareKey&&z.Index==index);
        Zones.Add(new(d.HardwareKey,index,d.Zones[index].Name,count));Validate();
    }
    internal static Device? MatchColor(IEnumerable<Device> inventory,SavedColor assignment){
        var matches=inventory.Where(d=>d.HardwareKey==assignment.HardwareKey).ToArray();
        return matches.Length==1&&matches[0].Key==assignment.Key?matches[0]:null;
    }
    internal IEnumerable<SavedColor> OrderedColors()=>Colors.OrderBy(c=>c.HardwareKey,StringComparer.Ordinal).ThenBy(c=>c.Zone??-1);
}

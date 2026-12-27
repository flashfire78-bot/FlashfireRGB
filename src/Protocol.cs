using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace FlashfireRGB;
internal readonly record struct Rgb(byte R, byte G, byte B)
{
    public uint Packed => (uint)(R | (G << 8) | (B << 16));
    public static Rgb From(uint x) => new((byte)x,(byte)(x>>8),(byte)(x>>16));
    public Rgb Scale(int pct) => new((byte)((R*pct+50)/100),(byte)((G*pct+50)/100),(byte)((B*pct+50)/100));
}
internal sealed record Mode(string Name,int Value,uint Flags,uint SpeedMin,uint SpeedMax,uint BrightMin,uint BrightMax,uint ColorsMin,uint ColorsMax,uint Speed,uint Bright,uint Direction,uint ColorMode,uint[] Colors);
internal sealed record Zone(string Name,int Count,int Offset,uint Min=0,uint Max=0,uint Flags=0)
{
    public bool CanResize => (Flags&2)!=0 && Max>Min && Max<=ushort.MaxValue;
}
internal sealed record Device(uint Id,int Type,string Name,string Vendor,string Key,int Active,Mode[] Modes,Zone[] Zones,string[] Leds,Rgb[] Colors,string HardwareKey="")
{
    public int Direct => Array.FindIndex(Modes,m=>m.Name.Equals("Direct",StringComparison.OrdinalIgnoreCase) && (m.Flags&32)!=0);
    public int Static => Array.FindIndex(Modes,m=>(m.Name.Equals("Static",StringComparison.OrdinalIgnoreCase)||m.Name.Equals("Solid",StringComparison.OrdinalIgnoreCase)||m.Name.Equals("Fixed",StringComparison.OrdinalIgnoreCase)) && (m.Flags&96)!=0);
    public int ColorModeIndex => Direct>=0?Direct:Static;
    public bool CanColor => ColorModeIndex>=0 && Colors.Length==Leds.Length && Colors.Length>0;
    public bool PerLed => CanColor && (Modes[ColorModeIndex].Flags&32)!=0;
    public bool CanZone => PerLed && Zones.Sum(z=>z.Count)==Leds.Length;
    public uint MaxZoneSize(int index)=>Name.Equals("ASUS TUF GAMING X570-PLUS (WI-FI)",StringComparison.OrdinalIgnoreCase)&&Zones[index].Name.Contains("Addressable RGB",StringComparison.OrdinalIgnoreCase)?Math.Min(120u,Zones[index].Max):Zones[index].Max;
    public override string ToString()=>Name+"  |  "+Leds.Length+" LEDs  |  "+Key[..Math.Min(6,Key.Length)];
}
internal sealed record ApplyRequest(string Key,int? Zone,Rgb Color,int Brightness);
internal sealed record ApplyResult(string Name,bool Sent,string Message,string Key="");
internal sealed class Protocol : IDisposable
{
    public const int Port=6742;
    private const uint Version=5;
    private const int MaxPacket=16*1024*1024;
    private readonly TcpClient tcp;
    private readonly NetworkStream stream;
    private bool topologyChanged;
    private Protocol(TcpClient client){tcp=client;tcp.ReceiveTimeout=5000;tcp.SendTimeout=5000;tcp.NoDelay=true;stream=tcp.GetStream();}
    public static Protocol Connect(int port=Port)
    {
        var c=new TcpClient(AddressFamily.InterNetwork);
        try { using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(3));c.ConnectAsync(IPAddress.Loopback,port,timeout.Token).AsTask().GetAwaiter().GetResult();var p=new Protocol(c);p.Send(0,40,U32(Version));var v=p.Read(40,0);if(v.Length!=4||BinaryPrimitives.ReadUInt32LittleEndian(v)<Version)throw new InvalidDataException("OpenRGB SDK 5 or newer required (use OpenRGB 1.1). ");p.Send(0,50,Encoding.UTF8.GetBytes("FlashfireRGB\0"));return p;}catch{c.Dispose();throw;}
    }
    private static byte[] U32(uint n){var b=new byte[4];BinaryPrimitives.WriteUInt32LittleEndian(b,n);return b;}
    private void Send(uint device,uint command,byte[] payload)
    {
        if(payload.Length>MaxPacket)throw new InvalidDataException("Packet exceeds limit.");var h=new byte[16];"ORGB"u8.CopyTo(h);BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(4),device);BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(8),command);BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(12),(uint)payload.Length);stream.Write(h);stream.Write(payload);
    }
    private byte[] Read(uint command,uint device)
    {
        for(int i=0;i<32;i++) {var h=new byte[16];stream.ReadExactly(h);if(!h.AsSpan(0,4).SequenceEqual("ORGB"u8))throw new InvalidDataException("Invalid SDK packet magic.");uint id=BinaryPrimitives.ReadUInt32LittleEndian(h.AsSpan(4)),cmd=BinaryPrimitives.ReadUInt32LittleEndian(h.AsSpan(8)),size=BinaryPrimitives.ReadUInt32LittleEndian(h.AsSpan(12));if(size>MaxPacket)throw new InvalidDataException("SDK packet too large.");var data=new byte[(int)size];stream.ReadExactly(data);if(cmd==command&&id==device)return data;if(cmd==100){topologyChanged=true;continue;}if(cmd is 51 or 53 or 101 or 102 or 103)continue;throw new InvalidDataException($"Unexpected SDK packet {cmd}.");}throw new IOException("Too many unsolicited SDK packets.");
    }
    internal static string ReadString(BinaryReader reader){int n=reader.ReadUInt16();if(n==0)return "";var b=reader.ReadBytes(n);if(b.Length!=n||b[^1]!=0)throw new InvalidDataException("Invalid SDK string.");return Encoding.UTF8.GetString(b,0,n-1);}
    private static void WriteString(BinaryWriter w,string value){var b=Encoding.UTF8.GetBytes(value);if(b.Length>=ushort.MaxValue)throw new InvalidDataException("SDK string too long.");w.Write((ushort)(b.Length+1));w.Write(b);w.Write((byte)0);}
    private static uint[] ReadColors(BinaryReader r){int n=r.ReadUInt16();var a=new uint[n];for(int i=0;i<n;i++)a[i]=r.ReadUInt32();return a;}
    private static Mode ReadMode(BinaryReader r)=>new(ReadString(r),r.ReadInt32(),r.ReadUInt32(),r.ReadUInt32(),r.ReadUInt32(),r.ReadUInt32(),r.ReadUInt32(),r.ReadUInt32(),r.ReadUInt32(),r.ReadUInt32(),r.ReadUInt32(),r.ReadUInt32(),r.ReadUInt32(),ReadColors(r));
    private static void Skip(BinaryReader r,int n){if(n<0||r.BaseStream.Length-r.BaseStream.Position<n)throw new EndOfStreamException();r.BaseStream.Position+=n;}
    internal static Device Parse(uint id,byte[] payload)
    {
        using var ms=new MemoryStream(payload,false);using var r=new BinaryReader(ms);if(r.ReadUInt32()!=payload.Length)throw new InvalidDataException("Controller data size differs.");int type=r.ReadInt32();string name=ReadString(r),vendor=ReadString(r);_ = ReadString(r);_=ReadString(r);string serial=ReadString(r),location=ReadString(r);int modeCount=r.ReadUInt16(),active=r.ReadInt32();if(modeCount>1024)throw new InvalidDataException("Too many modes.");Mode[] modes=new Mode[modeCount];for(int i=0;i<modeCount;i++)modes[i]=ReadMode(r);
        int zoneCount=r.ReadUInt16();if(zoneCount>4096)throw new InvalidDataException("Too many zones.");var zones=new Zone[zoneCount];int offset=0;for(int i=0;i<zoneCount;i++){string zone=ReadString(r);_=r.ReadInt32();uint min=r.ReadUInt32();uint max=r.ReadUInt32();uint count=r.ReadUInt32();if(count>ushort.MaxValue)throw new InvalidDataException("Invalid LED count.");Skip(r,r.ReadUInt16());int segments=r.ReadUInt16();for(int s=0;s<segments;s++){_=ReadString(r);Skip(r,12);}uint flags=r.ReadUInt32();zones[i]=new Zone(zone,(int)count,offset,min,max,flags);offset=checked(offset+(int)count);}
        int ledCount=r.ReadUInt16();var leds=new string[ledCount];for(int i=0;i<ledCount;i++){leds[i]=ReadString(r);Skip(r,4);}var colors=ReadColors(r).Select(Rgb.From).ToArray();int displayCount=r.ReadUInt16();for(int i=0;i<displayCount;i++){var display=ReadString(r);if(i<leds.Length&&!string.IsNullOrWhiteSpace(display))leds[i]=display;}Skip(r,4);if(ms.Position!=ms.Length)throw new InvalidDataException("Unknown controller format.");
        string identity=System.Text.Json.JsonSerializer.Serialize(new{type,name,vendor,serial,location,zones,leds});string key=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));string hw=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(new{type,name,vendor,serial,location}))));return new Device(id,type,name,vendor,key,active,modes,zones,leds,colors,hw);
    }
    public Device[] List()
    {
        topologyChanged=false;Send(0,0,[]);var count=Read(0,0);if(count.Length!=4)throw new InvalidDataException("Unexpected controller count packet.");uint n=BinaryPrimitives.ReadUInt32LittleEndian(count);if(n>512)throw new InvalidDataException("Too many controllers.");var list=new Device[n];for(uint i=0;i<n;i++){Send(i,1,U32(Version));list[i]=Parse(i,Read(1,i));}if(topologyChanged)throw new IOException("Device list changed during discovery; refresh again.");return list;
    }
    private static byte[] ColorsPacket(Rgb[] colors)
    {
        if(colors.Length>ushort.MaxValue)throw new InvalidDataException("Too many LEDs.");using var m=new MemoryStream();using var w=new BinaryWriter(m);w.Write((uint)(6+colors.Length*4));w.Write((ushort)colors.Length);foreach(var c in colors)w.Write(c.Packed);return m.ToArray();
    }
    private static byte[] ModePacket(int index,Mode mode,uint colorMode,uint[] colors)
    {
        if(colors.Length>ushort.MaxValue)throw new InvalidDataException("Too many mode colors.");using var m=new MemoryStream();using var w=new BinaryWriter(m);w.Write(0u);w.Write(index);WriteString(w,mode.Name);w.Write(mode.Value);w.Write(mode.Flags);w.Write(mode.SpeedMin);w.Write(mode.SpeedMax);w.Write(mode.BrightMin);w.Write(mode.BrightMax);w.Write(mode.ColorsMin);w.Write(mode.ColorsMax);w.Write(mode.Speed);w.Write(mode.Bright);w.Write(mode.Direction);w.Write(colorMode);w.Write((ushort)colors.Length);foreach(var c in colors)w.Write(c);m.Position=0;w.Write((uint)m.Length);return m.ToArray();
    }
    public ApplyResult[] Apply(IReadOnlyList<ApplyRequest> requests)
    {
        var current=List();var plan=new List<(Device Device,ApplyRequest Request)>();var results=new List<ApplyResult>();foreach(var request in requests){if(request.Brightness<0||request.Brightness>100)throw new ArgumentOutOfRangeException(nameof(requests));var matches=current.Where(d=>d.Key==request.Key).ToArray();if(matches.Length!=1)throw new InvalidOperationException("A device was disconnected, changed or ambiguous; refresh before applying any changes.");var d=matches[0];if(!d.CanColor){results.Add(new(d.Name,false,"Device does not advertise a supported Direct/Static color mode.",d.Key));continue;}if(request.Zone is int z&&(!d.CanZone||z<0||z>=d.Zones.Length||d.Zones[z].Count==0)){results.Add(new(d.Name,false,"Zone cannot be addressed safely; use whole-device mode or configure its LED count in OpenRGB.",d.Key));continue;}plan.Add((d,request));}
        if(plan.Select(x=>x.Device.Key).Distinct().Count()!=plan.Count)throw new InvalidOperationException("Duplicate target.");foreach(var (d,q) in plan){var color=q.Color.Scale(q.Brightness);var mode=d.Modes[d.ColorModeIndex];if(d.PerLed){var next=(Rgb[])d.Colors.Clone();if(q.Zone is int z){var zone=d.Zones[z];Array.Fill(next,color,zone.Offset,zone.Count);}else Array.Fill(next,color);if(d.Active!=d.ColorModeIndex||mode.ColorMode!=1)Send(d.Id,1101,ModePacket(d.ColorModeIndex,mode,1,mode.Colors));Send(d.Id,1050,ColorsPacket(next));}else{int n=(int)Math.Clamp((uint)Math.Max(1,mode.Colors.Length),mode.ColorsMin,mode.ColorsMax);if(n<1||n>ushort.MaxValue){results.Add(new(d.Name,false,"Unsupported static color count.",d.Key));continue;}Send(d.Id,1101,ModePacket(d.ColorModeIndex,mode,2,Enumerable.Repeat(color.Packed,n).ToArray()));}results.Add(new(d.Name,true,"Color command sent (device readback is not a physical confirmation).",d.Key));}return results.ToArray();
    }
    public void ResizeZone(string key,int index,int count)
    {
        var matches=List().Where(d=>d.Key==key).ToArray();
        if(matches.Length!=1)throw new InvalidOperationException("Controller identity missing or ambiguous; refresh first.");
        var d=matches[0];
        if(index<0||index>=d.Zones.Length)throw new ArgumentOutOfRangeException(nameof(index));
        var z=d.Zones[index];
        if(!z.CanResize||count<0||(uint)count<z.Min||(uint)count>d.MaxZoneSize(index))throw new InvalidOperationException("Zone size is not supported by the controller.");
        if(count==z.Count)return;
        var payload=new byte[8];BinaryPrimitives.WriteInt32LittleEndian(payload,index);BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(4),count);
        Send(d.Id,1000,payload);
    }
    public void Dispose(){stream.Dispose();tcp.Dispose();}
}

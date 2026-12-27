using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using FlashfireRGB;

static class Tests
{
    static int tests, failures;
    static void Check(bool p,string name){tests++;if(!p){failures++;Console.WriteLine("FAIL "+name);}else Console.WriteLine("PASS "+name);}
    static void Throws<T>(Action f,string label)where T:Exception{try{f();Check(false,label);}catch(T){Check(true,label);}catch(Exception e){Check(false,label+" wrong exception "+e.GetType());}}
    static void S(BinaryWriter w,string s){var b=Encoding.UTF8.GetBytes(s);w.Write((ushort)(b.Length+1));w.Write(b);w.Write((byte)0);}
    static byte[] ModeBytes(string name,uint flags,uint colorMode,uint[] colors){using var m=new MemoryStream();using var w=new BinaryWriter(m);S(w,name);w.Write(7);w.Write(flags);w.Write(0u);w.Write(100u);w.Write(0u);w.Write(100u);w.Write(1u);w.Write(4u);w.Write(20u);w.Write(90u);w.Write(0u);w.Write(colorMode);w.Write((ushort)colors.Length);foreach(var c in colors)w.Write(c);return m.ToArray();}
    static byte[] DeviceBytes(string name,string serial,bool direct,bool malformed=false,bool resizable=false,int zoneACount=2,uint[]? palette=null){using var m=new MemoryStream();using var w=new BinaryWriter(m);w.Write(0u);w.Write(1);S(w,name);S(w,"Synthetic");S(w,"Mock no hardware");S(w,"1");S(w,serial);S(w,"local");w.Write((ushort)1);w.Write(0);w.Write(ModeBytes(direct?"Direct":"Static",direct?32u:64u,direct?1u:2u,direct?[]:[0x332211u]));w.Write((ushort)2);foreach(string z in new[]{"Zone A","Zone B"}){S(w,z);w.Write(0);w.Write(resizable&&z=="Zone A"?0u:2u);w.Write(resizable&&z=="Zone A"?120u:2u);w.Write((uint)(z=="Zone A"?zoneACount:2));w.Write((ushort)0);w.Write((ushort)1);S(w,"segment");w.Write(0);w.Write(0u);w.Write((uint)(z=="Zone A"?zoneACount:2));w.Write(resizable&&z=="Zone A"?2u:0u);}var count=zoneACount+2;w.Write((ushort)count);for(int i=0;i<count;i++){S(w,"LED "+i);w.Write((uint)i);}w.Write((ushort)count);var colors=palette??new uint[]{0x030201,0x060504,0x090807,0x0C0B0A};for(int i=0;i<count;i++)w.Write(colors[i%colors.Length]);w.Write((ushort)count);for(int i=0;i<count;i++) S(w,"Pixel "+i);w.Write(0u);m.Position=0;w.Write((uint)m.Length+(malformed?1u:0u));return m.ToArray();}
    record Packet(uint Device,uint Command,byte[] Data);
    sealed class Mock : IDisposable
    {
        readonly TcpListener listener=new(IPAddress.Loopback,0);readonly Task server;public int Port=>((IPEndPoint)listener.LocalEndpoint).Port;public List<Packet> Commands=new();readonly byte[][] payloads;readonly bool change;readonly bool multi;readonly Action<Packet,byte[][]>? onWrite;
        public Mock(byte[][] payloads,bool change=false,bool multi=false,Action<Packet,byte[][]>? onWrite=null){this.payloads=payloads;this.change=change;this.multi=multi;this.onWrite=onWrite;listener.Start();server=Task.Run(Serve);}
        static Packet Read(NetworkStream s){var header=new byte[16];s.ReadExactly(header);if(!header.AsSpan(0,4).SequenceEqual("ORGB"u8))throw new IOException("bad magic");uint id=BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(4)),cmd=BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(8)),n=BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(12));if(n>1024*1024)throw new IOException();var b=new byte[(int)n];s.ReadExactly(b);return new(id,cmd,b);}
        static void Write(NetworkStream s,uint id,uint cmd,byte[] b){var h=new byte[16];"ORGB"u8.CopyTo(h);BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(4),id);BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(8),cmd);BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(12),(uint)b.Length);s.Write(h[..7]);s.Write(h[7..]);s.Write(b);}
        void Serve(){try{do{ServeOne();}while(multi);}catch(SocketException){}catch(ObjectDisposedException){}}
        void ServeOne(){using var client=listener.AcceptTcpClient();client.ReceiveTimeout=5000;using var s=client.GetStream();try{while(true){var p=Read(s);if(p.Command==40){Check(BitConverter.ToUInt32(p.Data)==5,"negotiation requests protocol 5");Write(s,0,40,BitConverter.GetBytes(6u));}else if(p.Command==50){Check(Encoding.UTF8.GetString(p.Data)=="FlashfireRGB\0","client name");}else if(p.Command==0)Write(s,0,0,BitConverter.GetBytes((uint)payloads.Length));else if(p.Command==1){if(change)Write(s,0,100,[]);Check(BitConverter.ToUInt32(p.Data)==5,"controller data uses protocol 5");Write(s,p.Device,1,payloads[p.Device]);}else {Commands.Add(p);onWrite?.Invoke(p,payloads);}}}catch(EndOfStreamException){}catch(IOException){}catch(ObjectDisposedException){}}
        public void Dispose(){listener.Stop();server.Wait(7000);}
    }
    static void Main(){var a=DeviceBytes("Synthetic direct","A",true);var b=DeviceBytes("Synthetic static","B",false);var da=Protocol.Parse(0,a);var db=Protocol.Parse(1,b);Check(da.Leds.Length==4&&da.Leds[0]=="Pixel 0"&&da.Zones[1].Offset==2&&da.CanZone,"parse two zones, segments, alternate display names");Check(da.Colors[0]==new Rgb(1,2,3)&&new Rgb(0x11,0x22,0x33).Packed==0x332211,"RGB wire byte order");Check(db.CanColor&&!db.CanZone,"static supports whole device only");Throws<InvalidDataException>(()=>Protocol.Parse(0,DeviceBytes("Bad","X",true,true)),"bad controller size refused");Throws<EndOfStreamException>(()=>Protocol.Parse(0,a[..(a.Length-1)].Select((x,i)=>i<4?BitConverter.GetBytes(a.Length-1)[i]:x).ToArray()),"truncated data refused");
        var mock=new Mock([a,b]);using(var p=Protocol.Connect(mock.Port)){var devices=p.List();Check(devices.Length==2&&devices[0].Key==da.Key,"actual socket discovery");var result=p.Apply([new(da.Key,1,new Rgb(200,100,50),50),new(db.Key,null,new Rgb(0x11,0x22,0x33),100)]);Check(result.Length==2&&result.All(x=>x.Sent),"direct zone and static whole-device reported sent");}mock.Dispose();Check(mock.Commands.Count==2,"only two explicit write commands");var update=mock.Commands[0];Check(update.Device==0&&update.Command==1050&&BitConverter.ToUInt32(update.Data)==22&&BitConverter.ToUInt16(update.Data,4)==4,"direct update framing and target");Check(BitConverter.ToUInt32(update.Data,6)==0x030201&&BitConverter.ToUInt32(update.Data,10)==0x060504&&BitConverter.ToUInt32(update.Data,14)==new Rgb(100,50,25).Packed&&BitConverter.ToUInt32(update.Data,18)==new Rgb(100,50,25).Packed,"zone update preserves other two LEDs and scales selected colors");var stat=mock.Commands[1];Check(stat.Device==1&&stat.Command==1101&&BitConverter.ToUInt32(stat.Data)==stat.Data.Length&&BitConverter.ToUInt32(stat.Data,stat.Data.Length-4)==0x332211,"static mode payload exact color and target");
        var dup=new Mock([a,a]);using(var p=Protocol.Connect(dup.Port))Throws<InvalidOperationException>(()=>p.Apply([new(da.Key,null,new Rgb(1,2,3),100)]),"ambiguous duplicate identities refuse writes");dup.Dispose();Check(dup.Commands.Count==0,"ambiguous devices received no writes");
        var missing=new Mock([b]);using(var p=Protocol.Connect(missing.Port))Throws<InvalidOperationException>(()=>p.Apply([new(da.Key,null,new Rgb(1,2,3),100)]),"missing device refusal");missing.Dispose();Check(missing.Commands.Count==0,"missing device received no writes");
        var changing=new Mock([a],true);using(var p=Protocol.Connect(changing.Port))Throws<IOException>(()=>p.List(),"hotplug notification refuses stale list");changing.Dispose();Check(changing.Commands.Count==0,"hotplug received no writes");
        var badZone=new Mock([b]);using(var p=Protocol.Connect(badZone.Port))Check(p.Apply([new(db.Key,0,new Rgb(1,2,3),100)])[0].Sent==false,"static mode cannot write a zone");badZone.Dispose();Check(badZone.Commands.Count==0,"unsupported zone received no writes");
        var resizeData=DeviceBytes("Resizable","R",true,resizable:true);var resized=Protocol.Parse(0,resizeData);
        Check(resized.Zones[0].CanResize&&resized.Zones[0].Min==0&&resized.Zones[0].Max==120&&!resized.Zones[1].CanResize,"parse actual configurable flag and bounds");
        var resizeMock=new Mock([resizeData]);using(var p=Protocol.Connect(resizeMock.Port)){p.ResizeZone(resized.Key,0,24);}resizeMock.Dispose();Check(resizeMock.Commands.Count==1&&resizeMock.Commands[0].Command==1000&&resizeMock.Commands[0].Device==0&&resizeMock.Commands[0].Data.Length==8&&BitConverter.ToInt32(resizeMock.Commands[0].Data)==0&&BitConverter.ToInt32(resizeMock.Commands[0].Data,4)==24,"explicit resize packet exact index/count");
        var resizeBad=new Mock([resizeData]);using(var p=Protocol.Connect(resizeBad.Port)){Throws<InvalidOperationException>(()=>p.ResizeZone(resized.Key,0,121),"refuse out-of-range resize");Throws<InvalidOperationException>(()=>p.ResizeZone(resized.Key,1,10),"refuse fixed zone resize");Throws<ArgumentOutOfRangeException>(()=>p.ResizeZone(resized.Key,-1,10),"refuse invalid index");}resizeBad.Dispose();Check(resizeBad.Commands.Count==0,"invalid resize emitted zero writes");
        var dupResize=new Mock([resizeData,resizeData]);using(var p=Protocol.Connect(dupResize.Port)){Throws<InvalidOperationException>(()=>p.ResizeZone(resized.Key,0,24),"ambiguous resize refuses");}dupResize.Dispose();Check(dupResize.Commands.Count==0,"ambiguous resize emitted zero writes");
        var settings=new LightingState();var whole=new ApplyRequest(da.Key,null,new Rgb(12,34,56),75);var z1=new ApplyRequest(da.Key,1,new Rgb(9,8,7),40);
        settings.RecordColor(da,whole);settings.RecordColor(da,z1);
        Check(settings.OrderedColors().Select(c=>c.Zone).SequenceEqual(new int?[]{null,1}),"startup orders whole-device color before zone override");
        settings.RecordColor(da,z1 with{Brightness=25});Check(settings.Colors.Count==2&&settings.Colors.Single(c=>c.Zone==1).Brightness==25,"last zone choice replaces only that zone");
        settings.RecordColor(db,new(db.Key, null,new Rgb(3,4,5),100));Check(settings.Colors.Count==3,"separate device identity preserved");
        settings.RecordColor(da,whole with{Color=new Rgb(5,6,7)});Check(settings.Colors.Count==2&&!settings.Colors.Any(c=>c.HardwareKey==da.HardwareKey&&c.Zone!=null),"new whole-device assignment clears past zone overrides only for its device");
        settings.RecordZone(resized,0,2);Check(settings.Zones.Count==1&&settings.Zones[0].Count==2,"explicit verified zone size recorded");
        var temp=Path.Combine(Path.GetTempPath(),"flashfirergb-state-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(temp);
        try{var path=Path.Combine(temp,"lighting.json");settings.Save(path);var restored=LightingState.Load(path);
            Check(restored.OrderedColors().SequenceEqual(settings.OrderedColors())&&restored.Zones.SequenceEqual(settings.Zones),"persisted startup assignments roundtrip exactly");
            Check(LightingState.MatchColor([db,da],restored.Colors.Single(c=>c.HardwareKey==da.HardwareKey))==da,"device reorder uses identity not index");
            Check(LightingState.MatchColor([db],restored.Colors.Single(c=>c.HardwareKey==da.HardwareKey))==null,"missing device skipped rather than guessed");
            Check(LightingState.MatchColor([da,da],restored.Colors.Single(c=>c.HardwareKey==da.HardwareKey))==null,"duplicate device skipped");
            Check(LightingState.MatchColor([da with{Key=new string('F',64)}],restored.Colors.Single(c=>c.HardwareKey==da.HardwareKey))==null,"changed topology skipped");
            File.WriteAllText(path,"{\"Version\":1,\"Colors\":[],\"Zones\":[],\"Unexpected\":true}");Throws<System.Text.Json.JsonException>(()=>LightingState.Load(path),"unexpected saved state fields refused");
            File.Delete(path);
        }finally{if(Directory.Exists(temp)&&!Directory.EnumerateFileSystemEntries(temp).Any())Directory.Delete(temp);}
        Throws<InvalidDataException>(()=>settings.RecordZone(resized,0,121),"unverified physical zone count not persisted");
        var fresh=DeviceBytes("Startup controller","R2",true,resizable:true,zoneACount:2);
        var configured=DeviceBytes("Startup controller","R2",true,resizable:true,zoneACount:3);
        var bootDevice=Protocol.Parse(0,configured);
        var boot=new LightingState();boot.RecordZone(bootDevice,0,3);
        boot.RecordColor(bootDevice,new(bootDevice.Key,null,new Rgb(100,50,25),100));boot.RecordColor(bootDevice,new(bootDevice.Key,1,new Rgb(10,20,30),100));boot.RecordColor(db,new(db.Key,null,new Rgb(4,5,6),100));
        var absent=Protocol.Parse(4,DeviceBytes("Absent","ABSENT",true));boot.RecordColor(absent,new(absent.Key,null,new Rgb(1,1,1),100));
        var unassigned=DeviceBytes("Unassigned","UNASSIGNED",true);var calls=new Mock([fresh,b,unassigned],multi:true,onWrite:(packet,payloads)=>{
            if(packet.Device==0&&packet.Command==1000)payloads[0]=configured;
            if(packet.Device==0&&packet.Command==1050){var n=BitConverter.ToUInt16(packet.Data,4);var colors=Enumerable.Range(0,n).Select(i=>BitConverter.ToUInt32(packet.Data,6+i*4)).ToArray();payloads[0]=DeviceBytes("Startup controller","R2",true,resizable:true,zoneACount:3,palette:colors);}
        });
        var replay=StartupRestore.Run(boot,()=>Protocol.Connect(calls.Port),()=>false,CancellationToken.None,0);calls.Dispose();
        Check(replay.Stable&&replay.ColorsSent==3&&replay.ZonesRequested==1&&replay.ZonesVerified==1&&replay.Skipped==1,"startup mock socket restores saved zone and colors, skips absent controller");
        Check(calls.Commands[0].Command==1000&&calls.Commands[0].Device==0&&calls.Commands.All(x=>x.Device!=2),"resize happens first; unassigned device receives no writes");
        var directBoot=calls.Commands.Where(x=>x.Device==0&&x.Command==1050).ToArray();
        Check(directBoot.Length==2&&BitConverter.ToUInt32(directBoot[1].Data,6)==new Rgb(100,50,25).Packed&&BitConverter.ToUInt32(directBoot[1].Data,6+3*4)==new Rgb(10,20,30).Packed,"startup zone override preserves whole color outside selected zone");
        var cancelReplay=StartupRestore.Run(boot,()=>throw new Exception("must not connect"),()=>true,CancellationToken.None,0);Check(cancelReplay.Cancelled&&cancelReplay.ColorsSent==0,"competing controller stops startup before connection");
        var emptyReplay=StartupRestore.Run(new LightingState(),()=>throw new Exception("must not connect"),()=>false,CancellationToken.None,0);Check(emptyReplay.ColorsSent==0&&emptyReplay.ZonesRequested==0,"no saved assignment does not connect or write");
        const string packagedProfile="""{"Detectors":{"detectors":{"Corsair Lighting Node Pro":true,"Corsair Lighting Node Core":true,"Untested":false}}}""";
        static Dictionary<string,bool> Choices(string value){using var doc=System.Text.Json.JsonDocument.Parse(value);return doc.RootElement.GetProperty("Detectors").GetProperty("detectors").EnumerateObject().ToDictionary(x=>x.Name,x=>x.Value.GetBoolean(),StringComparer.Ordinal);}
        var defaults=Choices(DetectorProfile.Build(packagedProfile,null));Check(defaults["Corsair Lighting Node Pro"]&&defaults["Corsair Lighting Node Core"]&&!defaults["Untested"],"service default enables verified Node Pro and Core only");
        var migrated=Choices(DetectorProfile.Build(packagedProfile,"""{"Detectors":{"detectors":{"Corsair Lighting Node Pro":true,"Corsair Lighting Node Core":false,"Untested":true,"Unknown":true}},"Server":{"host":"0.0.0.0"}}"""));
        Check(migrated["Corsair Lighting Node Pro"]&&!migrated["Corsair Lighting Node Core"]&&!migrated["Untested"]&&!migrated.ContainsKey("Unknown"),"service migrates tested portable choices without enabling untested or unknown detectors");
        Check(!DetectorProfile.Build(packagedProfile,"""{"Detectors":{"detectors":{}},"Server":{"host":"0.0.0.0"}}""").Contains("Server"),"service never imports portable server settings");
        Throws<InvalidDataException>(()=>DetectorProfile.Build(packagedProfile,"""{"Detectors":{"detectors":{"Corsair Lighting Node Pro":"true"}}}"""),"non-Boolean portable detector refused");
        Throws<InvalidDataException>(()=>DetectorProfile.Build(packagedProfile,"""{"Detectors":{"detectors":{"Corsair Lighting Node Pro":true,"Corsair Lighting Node Pro":false}}}"""),"duplicate portable detector refused");
        Check(new Rgb(255,127,0).Scale(0)==new Rgb(0,0,0)&&new Rgb(255,127,0).Scale(100)==new Rgb(255,127,0),"brightness endpoints and off");Console.WriteLine($"{tests-failures}/{tests} checks passed; {failures} failures.");Environment.ExitCode=failures==0?0:1;
    }
}

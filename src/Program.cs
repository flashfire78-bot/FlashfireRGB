using System.Diagnostics;
using System.Drawing;
using System.Net;
using System.Net.Sockets;
using System.Security.Principal;
using System.ServiceProcess;
using System.Windows.Forms;

namespace FlashfireRGB;
internal static class Program
{
    [STAThread] static void Main(string[] args){
        if(args.Contains("--service")){ServiceBase.Run(new LightingService());return;}
        if(args.Contains("--service-probe")){Environment.ExitCode=ServiceSupport.Probe();return;}
        ApplicationConfiguration.Initialize();
        if(!args.Contains("--demo")&&!args.Contains("--gui-probe")&&!args.Contains("--standard-user")&&!ServiceSupport.IsAdministrator()){
            try{var exe=Environment.ProcessPath??throw new InvalidOperationException("Executable path unavailable.");var psi=new ProcessStartInfo(exe){UseShellExecute=true,Verb="runas",WorkingDirectory=AppContext.BaseDirectory};foreach(var a in args)psi.ArgumentList.Add(a);Process.Start(psi);return;}
            catch(System.ComponentModel.Win32Exception){MessageBox.Show("Administrator launch cancelled. Use --standard-user for hardware that does not require elevation.","FlashfireRGB");return;}
        }
        if(args.Length==2&&args[0]=="--gui-probe"){using var form=new MainForm(true);try{form.Probe(args[1]);Environment.ExitCode=0;}catch(Exception ex){File.WriteAllText(Path.ChangeExtension(args[1],".txt"),ex.ToString());Environment.ExitCode=1;}return;}Application.Run(new MainForm(args.Contains("--demo")));}
}
internal sealed class MainForm : Form
{
    private readonly CheckedListBox list=new(){Dock=DockStyle.Fill,CheckOnClick=true,IntegralHeight=false};
    private readonly ComboBox zones=new(){DropDownStyle=ComboBoxStyle.DropDownList,Width=320};
    private readonly Button start=new(){Text="Start && detect",AutoSize=true};
    private readonly Button refresh=new(){Text="Refresh devices",AutoSize=true};
    private readonly Button all=new(){Text="Select all",AutoSize=true};
    private readonly Button none=new(){Text="Clear selection",AutoSize=true};
    private readonly Button choose=new(){Text="Choose color…",AutoSize=true};
    private readonly Button apply=new(){Text="Apply to checked devices",AutoSize=true};
    private readonly Button applyZone=new(){Text="Apply to zone",AutoSize=true};
    private readonly Button off=new(){Text="Off (black)",AutoSize=true};
    private readonly Button stop=new(){Text="Stop backend",AutoSize=true};
    private readonly Button resize=new(){Text="Configure LED count",AutoSize=true};
    private readonly Button installService=new(){Text="Install as Service",AutoSize=true};
    private readonly Button removeService=new(){Text="Remove as Service",AutoSize=true};
    private readonly Label serviceInfo=new(){AutoSize=true,Padding=new Padding(0,8,0,0)};

    private readonly Panel swatch=new(){Width=48,Height=34,BorderStyle=BorderStyle.FixedSingle};
    private readonly TrackBar brightness=new(){Minimum=0,Maximum=100,Value=60,TickFrequency=10,Width=245};
    private readonly Label percent=new(){Text="60%",AutoSize=true,Padding=new Padding(0,8,0,0)};
    private readonly Label info=new(){AutoSize=true,MaximumSize=new Size(710,0),Text="Close competing RGB software, then click Start & detect."};
    private readonly TextBox status=new(){Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,Dock=DockStyle.Fill,Height=90,BackColor=Color.FromArgb(31,36,43),ForeColor=Color.Gainsboro,BorderStyle=BorderStyle.FixedSingle};
    private readonly bool demo; private Process? ownedBackend;private Device[] devices=[];private bool busy;private bool closing;private bool backendConnected;
    private Color chosen=Color.FromArgb(32,145,255);
    private readonly string home=ServiceSupport.FindHome(AppContext.BaseDirectory);
    public MainForm(bool demoMode)
    {
        demo=demoMode; bool elevated=WindowsIdentity.GetCurrent() is { } id && new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator); Text="Flashfire RGB  |  Lightweight lighting control"+(elevated?"  [Administrator]":"");StartPosition=FormStartPosition.CenterScreen;Size=new Size(1000,800);MinimumSize=new Size(800,700);Font=new Font("Segoe UI",10);BackColor=Color.FromArgb(23,28,35);ForeColor=Color.Gainsboro;AutoScaleMode=AutoScaleMode.Dpi;
        var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=9,Padding=new Padding(18),BackColor=BackColor};layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,95));Controls.Add(layout);
        var title=new Label{Text="FLASHFIRE RGB",AutoSize=true,Font=new Font("Segoe UI Semibold",20),ForeColor=Color.FromArgb(109,201,255),Margin=new Padding(0,0,0,8)};layout.Controls.Add(title,0,0);layout.Controls.Add(new Label{Text="Local lights. No effects engine, account, telemetry, or background polling.",AutoSize=true,Margin=new Padding(0,0,0,12)},0,1);
        layout.Controls.Add(Row(start,refresh,stop,all,none),0,2);list.MinimumSize=new Size(0,110);list.BackColor=Color.FromArgb(32,39,48);list.ForeColor=ForeColor;layout.Controls.Add(list,0,3);
        layout.Controls.Add(Row(new Label{Text="Color",AutoSize=true,Padding=new Padding(0,8,0,0)},swatch,choose,new Label{Text="Brightness",AutoSize=true,Padding=new Padding(12,8,0,0)},brightness,percent),0,4);
        layout.Controls.Add(Row(apply,off,new Label{Text="Selected device zone",AutoSize=true,Padding=new Padding(8,8,0,0)},zones,applyZone,resize),0,5);layout.Controls.Add(Row(installService,removeService,serviceInfo),0,6);layout.Controls.Add(info,0,7);layout.Controls.Add(status,0,8);
        swatch.BackColor=chosen;brightness.ValueChanged+=(_,_)=>{percent.Text=brightness.Value+"%";UpdateSwatch();};list.SelectedIndexChanged+=(_,_)=>Selected();zones.SelectedIndexChanged+=(_,_)=>ZoneSelection();
        all.Click+=(_,_)=>{for(int i=0;i<list.Items.Count;i++)list.SetItemChecked(i,true);};none.Click+=(_,_)=>{for(int i=0;i<list.Items.Count;i++)list.SetItemChecked(i,false);};choose.Click+=(_,_)=>{using var d=new ColorDialog{Color=chosen,FullOpen=true};if(d.ShowDialog(this)==DialogResult.OK){chosen=d.Color;UpdateSwatch();}};refresh.Click+=async (_,_)=>await Work(RefreshDevices);start.Click+=async (_,_)=>await Work(StartBackend);stop.Click+=async (_,_)=>await Work(StopBackend);apply.Click+=async (_,_)=>await Work(()=>Apply(false,false));off.Click+=async (_,_)=>await Work(()=>Apply(true,false));applyZone.Click+=async (_,_)=>await Work(()=>Apply(false,true));resize.Click+=async (_,_)=>await Work(ConfigureZone);installService.Click+=async (_,_)=>await Work(InstallService);removeService.Click+=async (_,_)=>await Work(RemoveService);
        RefreshServiceButtons();
        FormClosing+=(_,e)=>{if(busy){e.Cancel=true;return;}closing=true;if(ownedBackend is {HasExited:false}){var answer=MessageBox.Show(this,"Keep the local OpenRGB backend running after closing Flashfire RGB?","Close",MessageBoxButtons.YesNoCancel,MessageBoxIcon.Question);if(answer==DialogResult.Cancel){closing=false;e.Cancel=true;}else if(answer==DialogResult.No)TerminateOwned();}};
        if(demo){Text+="  [SIMULATED DEVICES]";start.Enabled=stop.Enabled=false;Populate(DemoDevices());Log("DEMO MODE: all devices and actions are simulated. No socket or hardware access.");}else { Log("Click Start & detect to launch OpenRGB after closing competing RGB software. Only explicit Apply changes lights."); if(!elevated)Log("RAM discovery may require the Administrator launcher and signed PawnIO driver."); }
    }
    private FlowLayoutPanel Row(params Control[] items){var p=new FlowLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=true,Dock=DockStyle.Fill,Padding=new Padding(0,3,0,3),Margin=new Padding(0)};foreach(var c in items){if(c is Button b){b.BackColor=Color.FromArgb(44,58,73);b.ForeColor=ForeColor;b.FlatStyle=FlatStyle.Flat;b.FlatAppearance.BorderColor=Color.FromArgb(75,99,117);b.Padding=new Padding(3);b.Margin=new Padding(2,2,8,2);}p.Controls.Add(c);}return p;}
    private void UpdateSwatch(){var c=new Rgb(chosen.R,chosen.G,chosen.B).Scale(brightness.Value);swatch.BackColor=Color.FromArgb(c.R,c.G,c.B);}
    private void Log(string msg){if(status.TextLength>18000)status.Clear();status.AppendText($"{DateTime.Now:HH:mm:ss}  {msg}{Environment.NewLine}");}
    private static bool CompetingRgb()=>Process.GetProcessesByName("SignalRgb").Length>0||Process.GetProcessesByName("SignalRgbLauncher").Length>0;
    private async Task Work(Func<Task> action){if(busy||closing)return;busy=true;SetEnabled(false);try{await action();}catch(SocketException){backendConnected=false;Populate([]);Log("OpenRGB SDK server is not listening on 127.0.0.1:6742. Click Start & detect. If OpenRGB is already open, enable its local SDK server or close it first.");}catch(Exception ex){Log("ERROR: "+ex.GetBaseException().Message);}finally{busy=false;SetEnabled(true);Selected();}}
    private void SetEnabled(bool value){foreach(var c in new Control[]{list,zones,refresh,all,none,choose,apply,applyZone,off,brightness,resize,installService,removeService})c.Enabled=value;start.Enabled=value&&!demo;stop.Enabled=value&&!demo&&ownedBackend is {HasExited:false};if(value)RefreshServiceButtons();}
    private void Populate(Device[] next){var selected=list.CheckedItems.Cast<Device>().Select(d=>d.Key).ToHashSet();var current=(list.SelectedItem as Device)?.Key;devices=next;list.BeginUpdate();list.Items.Clear();foreach(var d in devices){int index=list.Items.Add(d,selected.Contains(d.Key));if(d.Key==current)list.SelectedIndex=index;}list.EndUpdate();if(list.SelectedIndex<0&&list.Items.Count>0)list.SelectedIndex=0;Selected();}
    private void Selected(){zones.Items.Clear();if(list.SelectedItem is not Device d){resize.Enabled=false;info.Text=devices.Length==0?EmptyInventoryText(backendConnected||demo):"Select a device to inspect zones.";applyZone.Enabled=false;return;}foreach(var z in d.Zones)zones.Items.Add(z.Name+" ("+z.Count+" LEDs)");if(zones.Items.Count>0)zones.SelectedIndex=0; info.Text=$"{d.Vendor} {d.Name} | {d.Leds.Length} LEDs | {d.Zones.Length} zones | {(d.CanColor?d.Modes[d.ColorModeIndex].Name:"No supported Direct/Static mode")}"+(d.CanZone?" | Zone control available":" | Whole device only / configure zones in OpenRGB");applyZone.Enabled=!busy&&d.CanZone&&d.Zones.Length>0;ZoneSelection();}
    private void ZoneSelection(){if(list.SelectedItem is Device d&&zones.SelectedIndex>=0&&zones.SelectedIndex<d.Zones.Length){var z=d.Zones[zones.SelectedIndex];resize.Enabled=!busy&&!demo&&z.CanResize;applyZone.Enabled=!busy&&d.CanZone&&z.Count>0;}else{resize.Enabled=false;applyZone.Enabled=false;}}
    private async Task ConfigureZone(){
        if(demo||list.SelectedItem is not Device d||zones.SelectedIndex<0)return;if(ServiceSupport.RestoreActive())throw new InvalidOperationException("Startup lighting restore is still running; wait a moment.");
        var index=zones.SelectedIndex;var z=d.Zones[index];if(!z.CanResize)throw new InvalidOperationException("Selected zone does not advertise a configurable size.");
        using var dialog=new Form{Text="Configure physical LED count",FormBorderStyle=FormBorderStyle.FixedDialog,StartPosition=FormStartPosition.CenterParent,ClientSize=new Size(470,205),MaximizeBox=false,MinimizeBox=false};
        var prompt=new Label{Text=$"{d.Name} / {z.Name}\nEnter the actual number of LEDs in this connected zone.\nAllowed safe range: {z.Min}–{d.MaxZoneSize(index)}. Zero disables the zone.\nOpenRGB may save the new zone configuration.",Location=new Point(14,12),Size=new Size(440,92)};
        var input=new NumericUpDown{Minimum=z.Min,Maximum=d.MaxZoneSize(index),Value=Math.Clamp((decimal)z.Count,z.Min,d.MaxZoneSize(index)),Location=new Point(14,110),Width=130};var ok=new Button{Text="Configure",DialogResult=DialogResult.OK,Location=new Point(245,155),Size=new Size(100,35)};var cancel=new Button{Text="Cancel",DialogResult=DialogResult.Cancel,Location=new Point(351,155),Size=new Size(100,35)};dialog.Controls.AddRange([prompt,input,ok,cancel]);dialog.AcceptButton=ok;dialog.CancelButton=cancel;
        if(dialog.ShowDialog(this)!=DialogResult.OK)return;
        var count=(int)input.Value;if(count==z.Count){ServiceSupport.SaveAssignments(home,state=>state.RecordZone(d,index,count));Log("Confirmed current LED count saved for startup.");return;}
        if(CompetingRgb())throw new InvalidOperationException("Close competing RGB software before changing LED configuration.");
        await Task.Run(()=>{using var p=Protocol.Connect();p.ResizeZone(d.Key,index,count);});
        Log("Zone configuration requested. Refreshing real hardware inventory; physical LED count remains your responsibility.");
        await Task.Delay(650);await RefreshDevices();
        var matches=devices.Where(x=>x.HardwareKey==d.HardwareKey).ToArray();
        if(matches.Length==1&&index<matches[0].Zones.Length&&matches[0].Zones[index].Count==count){ServiceSupport.SaveAssignments(home,state=>state.RecordZone(matches[0],index,count));Log("Configured LED count verified by SDK readback and saved for startup.");}else Log("Zone count not confirmed; check device inventory before applying colors.");
    }
    private void RefreshServiceButtons(){
        if(demo){installService.Enabled=removeService.Enabled=false;serviceInfo.Text="Simulated mode";return;}
        var state=ServiceSupport.State();serviceInfo.Text="Service: "+state+(state=="Running"&&ServiceSupport.RestoreActive()?" (restoring lighting)":"");installService.Enabled=!busy&&state=="not installed"&&ServiceSupport.IsAdministrator();removeService.Enabled=!busy&&state!="not installed"&&state!="unrecognized"&&ServiceSupport.IsAdministrator();
    }
    private async Task InstallService(){
        if(MessageBox.Show(this,"Install the lighting backend as an automatic Windows service? It runs with LocalSystem for supported RGB bus access, listens only on localhost, restores your saved lighting assignments, and does NOT manage cooling. Disable competing RGB app startup separately. Only install this on a trusted PC. Continue?","Install FlashfireRGB service",MessageBoxButtons.YesNo,MessageBoxIcon.Warning)!=DialogResult.Yes)return;
        if(CompetingRgb())throw new InvalidOperationException("Close SignalRGB before installing the service.");
        TerminateOwned();Populate([]);backendConnected=false;await Task.Run(()=>ServiceSupport.Install(home));Log("Service installed and configured for automatic startup and saved lighting restoration. Click Refresh devices to inspect the backend.");await Task.Delay(1500);await RefreshDevices();
    }
    private async Task RemoveService(){
        if(MessageBox.Show(this,"Stop and remove only the FlashfireRGB Windows service? Saved configuration and installed files will remain.","Remove FlashfireRGB service",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
        await Task.Run(ServiceSupport.Remove);backendConnected=false;Populate([]);Log("FlashfireRGB service removed; other applications unchanged.");
    }
    internal static string EmptyInventoryText(bool connected)=>connected?"Connected to OpenRGB; no supported RGB controllers in the inventory.":"Backend not connected. Click Start & detect (after closing competing RGB software).";
    private async Task RefreshDevices(){if(demo){Populate(DemoDevices());return;}if(CompetingRgb())throw new InvalidOperationException("SignalRGB is still running. Close it first; competing hardware controllers are unsafe.");var found=await Task.Run(()=>{using var p=Protocol.Connect();return p.List();});backendConnected=true;Populate(found);Log($"Detected {found.Length} RGB controllers via local OpenRGB; {found.Count(d=>d.CanColor)} with supported color mode.");}
    private async Task StartBackend(){if(CompetingRgb())throw new InvalidOperationException("Close SignalRGB before starting OpenRGB; nothing was stopped automatically.");if(ownedBackend is {HasExited:false}){await RefreshDevices();return;}if(ServiceSupport.State() is "Running" or "Stopped"){await Task.Run(ServiceSupport.StartRegistered);await Task.Delay(1500);await RefreshDevices();return;}if(Process.GetProcessesByName("OpenRGB").Length>0){await RefreshDevices();return;}if(await Task.Run(()=>{using var c=new TcpClient();try{c.Connect(IPAddress.Loopback,Protocol.Port);return true;}catch(SocketException){return false;}})){throw new InvalidOperationException("Port 6742 is already in use. Refresh only an existing trusted OpenRGB server.");}string exe=Path.Combine(home,"backend","OpenRGB Windows 64-bit","OpenRGB.exe");if(!File.Exists(exe)){using var picker=new OpenFileDialog{Filter="OpenRGB executable|OpenRGB.exe",Title="Select your official portable OpenRGB.exe"};if(picker.ShowDialog(this)!=DialogResult.OK)return;exe=picker.FileName;}
        var config=Path.Combine(home,"backend-config");Directory.CreateDirectory(config);var settings=Path.Combine(config,"OpenRGB.json");var tested=Path.Combine(home,"config","tested-detectors.json");if(!File.Exists(settings)&&File.Exists(tested))File.Copy(tested,settings);var psi=new ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Path.GetDirectoryName(exe)!};foreach(var arg in new[]{"--server","--server-host","127.0.0.1","--server-port","6742","--noautoconnect","--config",config})psi.ArgumentList.Add(arg);ownedBackend=Process.Start(psi)??throw new IOException("Could not start backend.");Log("Started portable OpenRGB (loopback only, separate config). Waiting for devices…");for(int i=0;i<10;i++){await Task.Delay(2000);if(ownedBackend.HasExited){backendConnected=false;throw new IOException("OpenRGB terminated before SDK connected. Check its local backend-config logs and verify the executable/driver.");}try{await RefreshDevices();if(devices.Length>0)return;}catch(SocketException){}catch(OperationCanceledException){}}Log("Backend startup wait ended. Zero devices may mean a missing driver, disabled detectors or unfinished detection. Use Refresh for another explicit inventory or Stop backend.");}
    private void TerminateOwned(){if(ownedBackend is {HasExited:false}){try{if(!ownedBackend.CloseMainWindow())ownedBackend.Kill();ownedBackend.WaitForExit(3000);}catch(InvalidOperationException){}}ownedBackend?.Dispose();ownedBackend=null;}
    private Task StopBackend(){TerminateOwned();backendConnected=false;Populate([]);Log("Stopped only the backend started by Flashfire RGB.");return Task.CompletedTask;}
    private async Task Apply(bool black,bool zoneOnly){var color=black?new Rgb(0,0,0):new Rgb(chosen.R,chosen.G,chosen.B);var b=black?0:brightness.Value;ApplyRequest[] req;if(zoneOnly){if(list.SelectedItem is not Device d||zones.SelectedIndex<0)return;req=[new(d.Key,zones.SelectedIndex,color,b)];}else req=list.CheckedItems.Cast<Device>().Select(d=>new ApplyRequest(d.Key,null,color,b)).ToArray();if(req.Length==0){Log("Check one or more devices first.");return;}if(demo){Log($"SIMULATED color #{color.R:X2}{color.G:X2}{color.B:X2}, {b}%, {req.Length} selected target(s). No physical changes.");return;}if(CompetingRgb())throw new InvalidOperationException("SignalRGB is running; no lights changed.");if(ServiceSupport.RestoreActive())throw new InvalidOperationException("Startup lighting restore is still running; wait a moment.");var report=await Task.Run(()=>{using var p=Protocol.Connect();return p.Apply(req);});foreach(var r in report)Log($"{r.Name}: {(r.Sent?"SENT":"SKIPPED")} – {r.Message}");var saved=report.Where(r=>r.Sent).Select(r=>req.Single(q=>q.Key==r.Key)).ToArray();
        if(saved.Length>0){
            try{ServiceSupport.SaveAssignments(home,state=>{foreach(var q in saved){var target=devices.Single(x=>x.Key==q.Key);state.RecordColor(target,q);}});Log($"{saved.Length} last-applied lighting assignment(s) saved for service startup.");}
            catch(Exception e){Log("Color command sent, but startup assignment could not be saved: "+e.GetBaseException().Message);}
        }
        Log("Done. A sent command is not proof that physical LEDs changed.");}
    internal void Probe(string file)
    {
        ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;Location=new Point(-30000,-30000);Show();Application.DoEvents();PerformLayout();if(list.Items.Count!=3)throw new InvalidOperationException("Demo controllers missing.");if(installService.Enabled||removeService.Enabled)throw new InvalidOperationException("Service controls enabled in demo.");if(!EmptyInventoryText(false).Contains("Start & detect")||!EmptyInventoryText(true).Contains("Connected to OpenRGB"))throw new InvalidOperationException("Backend state guidance is ambiguous.");all.PerformClick();if(list.CheckedItems.Count!=3)throw new InvalidOperationException("Select all failed.");none.PerformClick();if(list.CheckedItems.Count!=0)throw new InvalidOperationException("Clear select failed.");list.SelectedIndex=0;list.SetItemChecked(0,true);brightness.Value=25;UpdateSwatch();if(zones.Items.Count!=2||swatch.BackColor!=Color.FromArgb(8,36,64))throw new InvalidOperationException("Zone/brightness failure.");Apply(false,false).GetAwaiter().GetResult();Apply(true,false).GetAwaiter().GetResult();Apply(false,true).GetAwaiter().GetResult();if(!status.Text.Contains("SIMULATED color")||!status.Text.Contains("#000000"))throw new InvalidOperationException("Demo Apply/off failure.");using var bitmap=new Bitmap(Width,Height);DrawToBitmap(bitmap,new Rectangle(0,0,Width,Height));bitmap.Save(file,System.Drawing.Imaging.ImageFormat.Png);File.WriteAllText(Path.ChangeExtension(file,".txt"),"GUI PROBE PASS: production WinForms form, demo controller list, select all/clear, zone list, brightness, apply/off/zone events, screenshot. No hardware/network access.");
    }
    private static Device[] DemoDevices(){var mode=new Mode("Direct",0,32,0,0,0,100,0,0,0,100,0,1,[]);var st=new Mode("Static",1,64,0,0,0,100,1,1,0,100,0,2,[0]);return [new(0,0,"Example motherboard","DEMO","a",0,[mode],[new("Board",4,0),new("ARGB header",8,4)],Enumerable.Range(0,12).Select(i=>"LED "+i).ToArray(),new Rgb[12]),new(1,1,"Example memory module","DEMO","b",0,[mode],[new("DIMM",8,0)],Enumerable.Range(0,8).Select(i=>"LED "+i).ToArray(),new Rgb[8]),new(2,2,"Example graphics card","DEMO","c",0,[st],[new("Logo",1,0)],["Logo"],new Rgb[1])];}
}

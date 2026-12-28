// Run from Unreal after Build.ps1 -Step Simulation:
// dotnet run --project Simulation/Multiplayer -c Release -- Local/Simulation/CountyHost.exe --regional
// No shared references. Use the actual native client's order.json / frame.bin transport.
using System.Diagnostics;
using System.Text;
using System.Text.Json;

if(args.Length is <1 or >2 || args.Length==2&&args[1]!="--regional" || !File.Exists(args[0]))
    throw new ArgumentException("Expected a published CountyHost.exe path and optional --regional.");
string binary=Path.GetFullPath(args[0]);
var scratch=Directory.CreateTempSubdirectory("CountyPeers-");
try
{
    using var host=new Player(binary,scratch,"Host");
    using var guest=new Player(binary,scratch,"Guest");
    Console.WriteLine($"Separate simulation processes {host.Id} and {guest.Id}.");

    var original=host.Send("new",kind:"starter");
    var offline=guest.Send("new",kind:"classic",name:"Home");
    guest.Send("save",name:"Private");
    double x=original.X,y=original.Y;

    void Join(Frame expected)
    {
        var lobby=host.Send("sync");
        int port=int.Parse(lobby.Network.Split('|')[1]);
        Require(port>0&&port<=65535,"Automatic test port");
        guest.Send("join",name:"127.0.0.1",value:port);
        Wait("host snapshot",(h,g)=>g.Network.Contains("Connected to host")&&h.Network.Contains("2/8")
            &&g.Roads==expected.Roads&&g.Towns==expected.Towns&&g.Population==expected.Population
            &&g.Farms==expected.Farms&&g.Jobs==expected.Jobs&&g.Seed==expected.Seed);
    }
    (Frame h,Frame g) Wait(string label,Func<Frame,Frame,bool> predicate)
    {
        var elapsed=Stopwatch.StartNew();
        Frame h,g;
        do
        {
            h=host.Send("sync");
            g=guest.Send("sync");
            if(predicate(h,g))return (h,g);
            Thread.Sleep(20);
        }while(elapsed.Elapsed.TotalSeconds<45);
        throw new TimeoutException($"{label}: host {h}, guest {g}");
    }
    void Restored(Frame frame)
    {
        Require(frame.Network==""&&frame.Name==offline.Name&&frame.Roads==offline.Roads&&
            frame.Seconds==offline.Seconds&&frame.Heights.SequenceEqual(offline.Heights),"Recover the offline county");
    }

    host.Send("host");
    Join(original);
    string firstIdentity=File.ReadAllText(guest.Profile);
    Require(!File.Exists(host.Profile)&&firstIdentity.Contains("MilCaminos.MunicipalPlayer"),"Private guest identity");
    guest.Send("save",name:"Private",ok:false);
    guest.Send("load",name:"Private",ok:false);
    guest.Send("new",kind:"starter",ok:false);
    guest.Send("autofarms",ok:false);
    guest.Send("undo",ok:false);
    host.Send("load",name:"Private",ok:false);

    guest.Send("road",kind:"5",x:x-390,y:y+220,x2:x+450,y2:y+220);
    Wait("guest road",(h,g)=>h.Roads==original.Roads+1&&g.Roads==h.Roads);
    var expansion=host.Send("factory",x:x+50,y:y+255);
    Require(expansion.Jobs>original.Jobs,"Host adds jobs");
    Wait("host workplace",(h,g)=>h.Jobs==g.Jobs);
    // Compare the same patch in absolute metres even when the town centre differs.
    var before=host.Send("view",cx:x,cy:y);
    guest.Send("view",cx:x,cy:y);
    guest.Send("raise",x:x,y:y-210,radius:100);
    Wait("guest terrain",(h,g)=>!h.Heights.SequenceEqual(before.Heights)&&g.Heights.SequenceEqual(h.Heights));
    Console.WriteLine("Guest road and terrain, host industry, save restrictions and player isolation passed.");

    guest.Send("municipal",kind:"Claim",x:x,y:y);
    Wait("city ownership",(h,g)=>g.Status.Contains("claimed",StringComparison.OrdinalIgnoreCase));
    host.Send("municipal",kind:"Release",x:x,y:y,ok:false);
    var saved=host.Send("save",name:"Shared");
    Restored(guest.Send("disconnect"));
    host.Send("disconnect");
    var restored=host.Send("load",name:"Shared");
    Require(restored.Roads==saved.Roads&&restored.Jobs==saved.Jobs,"Restored host county");
    host.Send("host");
    Join(restored);
    guest.Send("municipal",kind:"Release",x:x,y:y);
    Wait("release after reconnect",(h,g)=>g.Status.Contains("independently",StringComparison.OrdinalIgnoreCase));
    Require(File.ReadAllText(guest.Profile)==firstIdentity,"Guest identity preserved");
    Console.WriteLine("Saved city ownership, restored host county and returning player identity passed.");

    var running=host.Send("tick",dt:15,value:3);
    host.Send("tick");
    var clock=guest.Send("sync");
    for(int i=0;i<30&&Math.Abs(clock.Seconds-running.Seconds)>=.005;i++)
    {
        Thread.Sleep(20);
        clock=guest.Send("sync");
    }
    Require(Math.Abs(clock.Seconds-running.Seconds)<.005,$"Paused guest clock {clock.Seconds} must match host {running.Seconds}");
    var paused=guest.Send("tick",dt:20,value:10);
    Require(Math.Abs(paused.Seconds-running.Seconds)<.005,"Guest cannot advance host clock");
    host.Send("disconnect");
    var lost=guest.Send("sync",ok:null);
    for(int i=0;i<120&&lost.Network!="";i++)
    {
        Thread.Sleep(20);
        lost=guest.Send("sync",ok:null);
    }
    Restored(lost);
    Require(!lost.Ok,"Host disconnect reported");
    Require(guest.Send("load",name:"Private").Roads==offline.Roads,"Guest's local save is intact");
    Console.WriteLine("Clock sync, host disconnect and offline recovery passed.");

    host.Send("new",kind:"classic");
    var fresh=host.Send("autofarms",value:0);
    host.Send("host");
    Join(fresh);
    guest.Send("town",x:x,y:y,startingHouseholds:17,ok:false);
    guest.Send("households",value:21,ok:false);
    var founded=host.Send("town",x:x,y:y,startingHouseholds:17);
    Require(founded.Towns==1&&founded.Population==0&&founded.Seconds==fresh.Seconds,"Host city placement");
    Wait("city placement",(h,g)=>h.Population==g.Population&&g.Towns==1&&g.Roads==h.Roads);
    var growing=host.Send("tick",dt:2,value:1);
    Require(growing.Roads>founded.Roads&&growing.Population<51,"Expected staged construction");
    Wait("streets under construction",(h,g)=>h.Population==g.Population&&g.Roads==h.Roads);
    for(int i=0;i<50&&growing.Population<51;i++)growing=host.Send("tick",dt:5,value:5);
    Require(growing.Population==51,"Host must stop at the target");
    Wait("released lots",(h,g)=>g.Population==51&&g.Roads==h.Roads);
    guest.Send("disconnect");
    Join(growing);
    guest.Send("disconnect");
    host.Send("disconnect");
    Console.WriteLine("Host-only placement, gradual construction, completed households and reconnect passed.");

    if(args.Contains("--regional"))
    {
        var region=host.Send("new",kind:"CO",seed:"PCW20-CO-360183-50-50-50-50-R");
        Require(region.Roads>0&&region.Farms>0,"Populated regional world");
        host.Send("host");
        Join(region);
        Console.WriteLine($"Regional transfer passed: {region.Roads} roads, {region.Farms} farms, {region.Population} residents.");
        guest.Send("disconnect");
        host.Send("disconnect");
    }
}
finally {scratch.Delete(true);}

static void Require(bool valid,string label)
{
    if(!valid)throw new InvalidOperationException(label);
}

sealed record Frame(bool Ok,string Status,string Seed,string Name,double X,double Y,double Seconds,string Network,
    int Population,int Jobs,int Towns,int Farms,int Roads,float[] Heights);

sealed class Player:IDisposable
{
    readonly string role,session;
    readonly Process process;
    public int Id=>process.Id;
    public string Profile {get;}
    public Player(string binary,DirectoryInfo scratch,string role)
    {
        this.role=role;
        var home=scratch.CreateSubdirectory(role);
        session=home.CreateSubdirectory("Session").FullName;
        string root=home.CreateSubdirectory("County data").FullName;
        Profile=Path.Combine(root,"TestProfile","Player.json");
        var start=new ProcessStartInfo(binary){
            WorkingDirectory=home.FullName,UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,
            ArgumentList={session,Environment.ProcessId.ToString(),root,"--loopback-test"}
        };
        foreach(string key in new[]{"LOCALAPPDATA","APPDATA","TEMP","TMP","DOTNET_CLI_HOME"})
            start.Environment[key]=home.CreateSubdirectory(key).FullName;
        process=Process.Start(start)??throw new IOException("Unable to start "+role);
    }

    public Frame Send(string action,string kind="",string name="",string seed="",double x=0,double y=0,
        double x2=0,double y2=0,double value=0,double dt=0,double cx=0,double cy=0,double radius=0,bool? ok=true,int startingHouseholds=0)
    {
        var command=new{action,kind,name,seed,startingHouseholds,x,y,x2,y2,value,dt,cx,cy,radius,span=1000,grid=33,horizon=action=="new"};
        string request=Path.Combine(session,"order.json"),answer=Path.Combine(session,"frame.bin");
        File.WriteAllText(request+".tmp",JsonSerializer.Serialize(command));
        File.Move(request+".tmp",request);
        var watch=Stopwatch.StartNew();
        while(!File.Exists(answer))
        {
            if(process.HasExited)throw new IOException($"{role} exited {process.ExitCode} during {action}.");
            if(watch.Elapsed.TotalSeconds>120)throw new TimeoutException($"{role} timed out on {action}.");
            Thread.Sleep(5);
        }
        FileStream OpenFrame()
        {
            // Windows may expose the new name before closing the rename handle.
            for(int attempt=0;;attempt++)
            {
                try { return File.OpenRead(answer); }
                catch(IOException ex) when((ex.HResult&0xffff)==32&&attempt<40){Thread.Sleep(5);}
            }
        }
        Frame result;
        using(var r=new BinaryReader(OpenFrame()))
        {
            string ReadText()
            {
                int count=r.ReadInt32();
                if(count<0||count>65536)throw new InvalidDataException("Invalid string in host frame.");
                return Encoding.UTF8.GetString(r.ReadBytes(count));
            }
            if(r.ReadInt32()!=0x4D435507)throw new InvalidDataException("Unexpected host protocol.");
            bool accepted=r.ReadBoolean();
            r.ReadBoolean();r.ReadBoolean();
            string status=ReadText();ReadText();
            string code=ReadText(),title=ReadText();ReadText();
            r.BaseStream.Seek(4*sizeof(double),SeekOrigin.Current); // Display window and world extent
            double time=r.ReadDouble();r.ReadDouble();r.ReadDouble();
            double focusX=r.ReadDouble(),focusY=r.ReadDouble();r.ReadDouble();
            string network=ReadText();
            int population=r.ReadInt32(),jobs=r.ReadInt32(),towns=r.ReadInt32(),farms=r.ReadInt32(),roads=r.ReadInt32();
            int saves=r.ReadInt32();
            for(int i=0;i<saves;i++)ReadText();
            ReadText();ReadText();
            r.ReadInt32();r.ReadInt32(); // current and resume speed
            ReadText();r.ReadBoolean();r.ReadBoolean();
            r.ReadInt32();r.ReadDouble();r.ReadDouble();
            int details=r.ReadInt32();
            for(int i=0;i<details;i++)ReadText();
            int n=r.ReadInt32();
            if(n!=command.grid)throw new InvalidDataException($"{role} got an empty view for {action}: {status}");
            float[] heights=new float[n*n];
            for(int i=0;i<heights.Length;i++)heights[i]=r.ReadSingle();
            r.BaseStream.Seek(8*n*n,SeekOrigin.Current);
            int shapes=r.ReadInt32();
            for(int i=0;i<shapes;i++){ReadText();r.BaseStream.Seek(84,SeekOrigin.Current);}
            bool natural=r.ReadBoolean();
            double horizon=r.ReadDouble();
            int samples=r.ReadInt32();
            if(samples!=(command.horizon?(code.StartsWith("PCW21-")?24576:6144):0) || r.BaseStream.Length-r.BaseStream.Position<12L*samples+4 ||
               (command.horizon&&(!natural || !(horizon is >1 and <=16))))
                throw new InvalidDataException("Unexpected horizon payload.");
            for(int i=0;i<samples*2;i++)
                if(!float.IsFinite(r.ReadSingle()))throw new InvalidDataException("Invalid horizon sample.");
            r.BaseStream.Seek(4*samples,SeekOrigin.Current);
            int groves=r.ReadInt32();
            if(groves is <0 or >12000||groves%2!=0||r.BaseStream.Length-r.BaseStream.Position<4L*groves+1)
                throw new InvalidDataException("Invalid distant canopy payload.");
            r.BaseStream.Seek(4L*groves,SeekOrigin.Current);
            int side=r.ReadInt32();
            if(side is <0 or >1025)throw new InvalidDataException("Invalid analysis tile.");
            r.BaseStream.Seek(4L*side*side,SeekOrigin.Current);
            bool layers=r.ReadBoolean();
            if(r.BaseStream.Length-r.BaseStream.Position!=(layers?16L*(n*n+samples):0L))
                throw new InvalidDataException("Invalid material payload.");
            result=new Frame(accepted,status,code,title,focusX,focusY,time,network,population,jobs,towns,farms,roads,heights);
        }
        File.Delete(answer);
        if(ok!=null&&ok!=result.Ok)throw new InvalidOperationException($"{role} {action} {kind}: {result}");
        return result;
    }

    public void Dispose()
    {
        using(process)
        {
            if(!process.HasExited)
            {
                File.WriteAllText(Path.Combine(session,"stop"),"");
                if(!process.WaitForExit(10000))
                {
                    process.Kill();
                    process.WaitForExit();
                    throw new TimeoutException(role+" failed to shut down.");
                }
            }
            if(process.ExitCode!=0)throw new IOException($"{role} exited {process.ExitCode}.");
        }
    }
}

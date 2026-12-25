using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using ProjectCounty.Foundation;
using Application=UnityEngine.Application;

// Run the same orders as the game on a disposable county. The two roles
// synchronize through actual game state. No auxiliary listener is needed.
static class LanCheck
{
    public static int Run(string[] args)
    {
        bool interactive=args is ["--lan-check"] && !Console.IsInputRedirected;
        string? log=null;
        int result=1;
        void Write(string message)
        {
            Console.WriteLine(message);
            if(log!=null)File.AppendAllText(log,message+Environment.NewLine);
        }
        try
        {
            IPAddress address=IPAddress.Loopback;
            int port=0;
            if(interactive)
            {
                Console.WriteLine("MIL CAMINOS    /    Multiplayer check");
                Console.WriteLine("Run the same game build on both computers. Use a trusted private LAN.");
                Console.WriteLine("The check creates a temporary county. It never opens your saves.\n");
                Console.WriteLine("1    Host on this PC");
                Console.WriteLine("2    Join from this PC");
                Console.WriteLine("3    Run both players locally");
                Console.WriteLine("0    Cancel");
                Console.Write("\nSelect a mode > ");
                string? mode=Console.ReadLine()?.Trim();
                if(mode is "0" or null)return 0;
                if(mode=="1")
                {
                    var ips=LocalAddresses();
                    Check(ips.Length>0,"No private IPv4 adapter is active. Connect to your home network.");
                    int index=1;
                    if(ips.Length>1)
                    {
                        for(int i=0;i<ips.Length;i++)Console.WriteLine($"  {i+1}    {ips[i].Address}    {ips[i].Name}");
                        Console.Write("Choose the adapter on your shared network > ");
                        Check(int.TryParse(Console.ReadLine(),out index)&&index>=1&&index<=ips.Length,"Invalid adapter.");
                    }
                    address=ips[index-1].Address;
                }
                else if(mode=="2")
                {
                    Console.Write("Enter the IPv4 address and port shown on the host (example 192.168.1.8:52170) > ");
                    string input=Console.ReadLine()?.Trim()??"";
                    if(!IPEndPoint.TryParse(input,out var endpoint)||input!=endpoint.ToString()||
                        !Application.PrivateAddress(endpoint.Address)||endpoint.Port==0)
                        throw new InvalidDataException("Enter the private IPv4 address and port from the host screen.");
                    Check(!LocalAddresses().Any(ip=>ip.Address.Equals(endpoint.Address)),
                        "Use the host address on the other computer, or choose option 3 for a local check.");
                    address=endpoint.Address;
                    port=endpoint.Port;
                }
                else Check(mode=="3","Choose one of the displayed options.");
                var reports=Directory.CreateDirectory(Path.Combine(Environment.GetFolderPath(
                    Environment.SpecialFolder.LocalApplicationData),"Mil Caminos","Network checks"));
                log=Path.Combine(reports.FullName,$"Check-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.txt");
                Console.WriteLine("Results will be saved to "+log);
                Write($"Mil Caminos multiplayer check, {DateTime.UtcNow:u}");
            }
            else if(args is ["--lan-loopback-guest",var endpoint])
                Check(int.TryParse(endpoint,out port)&&port is >=1 and <=65535,"Invalid local test port.");
            else Check(args is ["--lan-test"],"Start Check Multiplayer from the game folder.");

            var scratch=Directory.CreateTempSubdirectory("MilCaminos-Lan-");
            try
            {
                Application.UseCheckProfile(scratch.CreateSubdirectory("Profile").FullName,
                    address,typeof(LanCheck).Module.ModuleVersionId);
                bool local=address.Equals(IPAddress.Loopback);
                Write((local?"Local ":"LAN ")+(port==0?"host":"guest")+" check");
                using var controller=new CountyController();
                var scenario=new Scenario(controller,scratch.FullName,Write);
                if(port==0)scenario.Host(local,address);
                else scenario.Guest(address,port);
            }
            finally {scratch.Delete(true);}
            Write(port==0?"PASS   Host checks completed.":"PASS   Guest checks completed.");
            result=0;
        }
        catch(Exception error)
        {
            string failure="FAIL   "+error.GetBaseException().Message;
            try {Write(failure);}catch(IOException){Console.Error.WriteLine(failure);}
            Console.WriteLine("Verify both PCs use the same build and private network. Start Host first and use its current port.");
        }
        if(interactive)
        {
            Console.WriteLine("Press Enter to close.");
            Console.ReadLine();
        }
        return result;
    }

    static void Check(bool condition,string message)
    {
        if(!condition)throw new InvalidOperationException(message);
    }

    static (IPAddress Address,string Name)[] LocalAddresses()=>NetworkInterface.GetAllNetworkInterfaces()
        .Where(i=>i.OperationalStatus==OperationalStatus.Up&&i.NetworkInterfaceType!=NetworkInterfaceType.Loopback)
        .SelectMany(i=>i.GetIPProperties().UnicastAddresses.Select(a=>(a.Address,i.Name)))
        .Where(ip=>Application.PrivateAddress(ip.Address)).Distinct().ToArray();

    static Process StartLocalGuest(int port)
    {
        string exe=Environment.ProcessPath??throw new IOException("Cannot locate the simulation runtime.");
        var start=new ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,
            RedirectStandardOutput=true,RedirectStandardError=true};
        if(Path.GetFileNameWithoutExtension(exe).Equals("dotnet",StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(typeof(LanCheck).Assembly.Location);
        start.ArgumentList.Add("--lan-loopback-guest");
        start.ArgumentList.Add(port.ToString());
        return Process.Start(start)??throw new IOException("Could not start the local guest.");
    }

    sealed class Scenario(CountyController game,string scratch,Action<string> write)
    {
        const int Grid=33;
        const double Span=1000;
        double x,y;

        // Sample the terrain nearest the expected brush centre in world metres.
        static float Probe(Snapshot frame,int east)
        {
            int Cell(int offset)=>(int)Math.Round((.5+offset/Span)*(Grid-1));
            return frame.heights[Cell(-210)*Grid+Cell(east)];
        }

        Snapshot Send(Order order,bool accepted=true)
        {
            order.saveRoot=scratch;
            order.grid=Grid;
            order.span=Span;
            order.cx=x;
            order.cy=y;
            Snapshot frame=game.Handle(order);
            Check(frame.ok==accepted,$"{order.action} returned an unexpected result. {frame.status}");
            return frame;
        }

        Snapshot Until(string label,Func<Snapshot,bool> ready,int seconds=60,Process? peer=null)
        {
            var time=Stopwatch.StartNew();
            do
            {
                Snapshot frame=Send(new(){action="sync"});
                if(ready(frame))return frame;
                if(peer is {HasExited:true,ExitCode:not 0})
                    throw new InvalidOperationException("Local guest failed. "+peer.StandardOutput.ReadToEnd()+peer.StandardError.ReadToEnd());
                Thread.Sleep(40);
            }while(time.Elapsed.TotalSeconds<seconds);
            throw new TimeoutException("Timed out waiting for "+label+".");
        }

        Snapshot Start()
        {
            var frame=Send(new(){action="new",kind="starter"});
            x=frame.cx;y=frame.cy;
            Check(frame.towns>0&&frame.jobs>0&&frame.roads>0,"The starter county failed to initialize.");
            return frame;
        }

        public void Host(bool local,IPAddress address)
        {
            var county=Start();
            var lobby=Send(new(){action="host"});
            int port=int.Parse(lobby.network.Split('|')[1]);
            Check(port>0,"A test port was not assigned.");
            if(!local)Console.WriteLine($"\nEnter this on the other PC   {address}:{port}\n");
            using Process? peer=local?StartLocalGuest(port):null;
            try
            {
                write("Waiting for the guest to join and build a road.");
                Until("the guest road",f=>f.network.Contains("2/8")&&f.roads==county.roads+1,local?90:300,peer);
                var work=Send(new(){action="factory",x=x+50,y=y+255});
                Check(work.jobs>county.jobs,"The new processor did not create jobs.");
                var first=Probe(work,0);
                var edited=Until("guest terrain change",f=>Probe(f,0)>first,peer:peer);
                write($"Confirmed guest construction. {edited.roads} roads and {edited.jobs} jobs.");
                var terrain=Probe(edited,215);
                var tick=Send(new(){action="tick",dt=15,value=3});
                Send(new(){action="tick"});
                // The guest sends a second edit only after it sees the new time.
                Until("clock acknowledgement",f=>Probe(f,215)>terrain,peer:peer);
                var ack=Send(new(){action="tick",dt=1,value=1});
                Check(Near(ack.seconds,tick.seconds+1),"Host clock failed to advance.");
                Send(new(){action="tick"});
                Until("guest departure",f=>f.network.Contains("1/8"),peer:peer);
                var saved=Send(new(){action="save",name="Host"});
                Send(new(){action="disconnect"});
                Send(new(){action="new",kind="classic"});
                var load=Send(new(){action="load",name="Host"});
                Check(load.roads==saved.roads&&load.jobs==saved.jobs&&Near(load.seconds,saved.seconds)&&
                    load.heights.SequenceEqual(saved.heights),"Shared county changed on reload.");
                write("Guest acknowledged the clock. Host save and reload verified.");
                if(peer!=null)
                {
                    Check(peer.WaitForExit(60000),"Guest did not exit.");
                    write(peer.StandardOutput.ReadToEnd().Trim());
                    Check(peer.ExitCode==0,"Guest failed. "+peer.StandardError.ReadToEnd());
                }
            }
            finally
            {
                if(peer is {HasExited:false})
                {
                    // Give the guest time to observe the closed test server.
                    Send(new(){action="disconnect"});
                    if(!peer.WaitForExit(10000)){peer.Kill();peer.WaitForExit();}
                }
            }
        }

        static bool Near(double a,double b)=>Math.Abs(a-b)<.005;

        void ConfirmEdit(int east,float before,double pausedTime)
        {
            // The running tick and the pause can arrive on separate network
            // frames. A single matching timestamp could still be moving.
            bool seen=false;
            Until($"terrain edit and paused clock at {pausedTime:F1} s",s=>{
                bool match=Probe(s,east)>before&&Near(s.seconds,pausedTime);
                bool stable=match&&seen;
                seen=match;
                return stable;
            });
        }

        public void Guest(IPAddress address,int port)
        {
            var expected=Start();
            Send(new(){action="new",kind="classic",name="Private"});
            var old=Send(new(){action="save",name="Private"});
            Send(new(){action="join",name=address.ToString(),value=port});
            var joined=Until("starter snapshot",s=>s.network.Contains("Connected to host"));
            Check(joined.roads==expected.roads&&joined.jobs==expected.jobs&&joined.population==expected.population&&
                joined.towns==expected.towns&&Near(joined.seconds,expected.seconds),"Received the wrong starter state.");
            Send(new(){action="save",name="Private"},false);
            Send(new(){action="new",kind="classic"},false);
            foreach(var restricted in new[]{"record","stoprecord","replay","step","live","report"})
                Send(new(){action=restricted},false);
            write("Received the county and verified guest restrictions.");
            Send(new(){action="road",kind="5",x=x-390,y=y+220,x2=x+450,y2=y+220});
            var work=Until("host industry",s=>s.roads==expected.roads+1&&s.jobs>expected.jobs);
            var terrain=Probe(work,0);
            Send(new(){action="raise",x=x,y=y-210,radius=100});
            ConfirmEdit(0,terrain,expected.seconds+15);
            var paused=Send(new(){action="tick",dt=20,value=10});
            Check(Near(paused.seconds,expected.seconds+15),"Guest changed the shared clock.");
            var before=Probe(paused,215);
            Send(new(){action="raise",x=x+215,y=y-210,radius=100});
            ConfirmEdit(215,before,expected.seconds+16);
            write($"Host industry and clock verified. {work.roads} roads and {work.jobs} jobs.");
            var offline=Send(new(){action="disconnect"});
            Check(offline.network==""&&offline.name==old.name&&offline.roads==old.roads&&Near(offline.seconds,old.seconds)&&
                offline.heights.SequenceEqual(old.heights),
                "Guest did not return to the original world.");
            var local=Send(new(){action="load",name="Private"});
            Check(local.roads==old.roads&&Near(local.seconds,old.seconds)&&local.heights.SequenceEqual(old.heights),
                "Guest's private save changed.");
            write("Guest disconnect restored the private county.");
        }
    }
}

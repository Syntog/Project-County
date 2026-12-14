#if UNITY_EDITOR
using System;
using System.Diagnostics;
using System.Threading;

namespace ProjectCounty.Foundation
{
    public static class GameWaterCheck
    {
        public static void Verify()
        {
            var map=new TerrainMap();
            var copy=new TerrainMap();
            using var water=new WaterWorld(map);
            using var replica=new WaterWorld(copy);
            using var host=new TerrainSession(map,water);
            using var guest=new TerrainSession(copy,replica);
            host.Host(0);
            Require(host.Port>0,"Could not start the save/load test host.");

            // Save before the first Update, then pour again into the already sampled tile.
            var key=WaterWorld.TileAt(TerrainMap.Start.X,TerrainMap.Start.Z);
            var point=new MapPoint((key.X+.5)*WaterWorld.TileMeters,(key.Z+.5)*WaterWorld.TileMeters);
            host.SetSimulationSpeed(0);
            double stopped=host.Clock.Seconds;
            water.Pour(point.X,point.Z,2800);
            Require(Math.Abs(Volume(water.CaptureSave())-2800)<1,"The first pending pour was lost.");
            water.Pour(point.X,point.Z,1400);
            var frames=water.CaptureSave();
            Require(host.Clock.Seconds==stopped&&water.Steps==0,"Saving advanced a paused simulation.");
            host.SetSimulationSpeed(1);
            Require(Math.Abs(Volume(frames)-4200)<1,"The second queued pour was lost.");
            Require(!WaterFrame.ValidSnapshot(new[]{frames[0],frames[0]})&&
                !WaterFrame.ValidSnapshot(new[]{new WaterFrame{samples="broken"}}),"Invalid water tiles passed validation.");
            host.SetAutomaticFarms(false);
            Require(host.SetRuralEnabled(false),"The host could not pause rural growth.");
            var game=new GameState{seconds=120,speed=5,focusX=point.X,focusZ=point.Z,range=5400,pitch=54};
            var saved=TerrainMap.ParseSave(map.CreateSave(frames,game));
            saved.rural.cursor=3;
            saved.rural.wait=.875;

            // Connect to a different, later world, then load the saved world while connected.
            host.Clock.Restore(7200);
            water.Replace(null);
            host.SetAutomaticFarms(true);
            host.SetRuralEnabled(true);
            var other=new MapPoint(point.X+5*WaterWorld.TileMeters,point.Z);
            var oldKey=WaterWorld.TileAt(other.X,other.Z);
            host.Sculpt(new TerrainSession.Dab{x=other.X,z=other.Z,radius=60,strength=1,seconds=.1f,mode=BrushMode.Raise});
            host.FinishSculpt();
            host.Pour(other,1000);
            guest.Join("127.0.0.1",host.Port);
            Wait(()=>guest.Ready&&copy.Towns.RuralEnabled&&copy.EditCount>0&&replica.Surfaces.ContainsKey(oldKey),
                "The guest did not receive the initial map.");
            bool blocked=false;
            try {guest.LoadSave(saved);}
            catch(InvalidOperationException){blocked=true;}
            Require(blocked&&copy.EditCount>0,"The guest was able to load a shared game.");

            host.LoadSave(saved);
            // No guest pump yet. This edit was made against the old map.
            guest.Sculpt(new TerrainSession.Dab{x=other.X,z=other.Z,radius=60,strength=1,seconds=.1f,mode=BrushMode.Raise});
            guest.FinishSculpt();
            Require(map.EditCount==0&&host.SimulationSpeed==5&&host.Clock.Seconds is >=120 and <240&&
                water.Surfaces[key].Frame.samples==frames[0].samples,"The host did not restore its water or clock.");
            // Check the exact received frame before allowing the solver to publish subsequent frames.
            Wait(()=>guest.Ready&&copy.EditCount==0&&!guest.AutomaticFarmsEnabled&&!copy.Towns.RuralEnabled&&
                copy.Towns.RuralCursor==3&&Math.Abs(copy.Towns.RuralWait-.875)<.001&&
                guest.SimulationSpeed==5&&guest.Clock.Seconds is >=120 and <240&&
                replica.Surfaces.Count==1&&replica.Surfaces.TryGetValue(key,out var tile)&&tile.Frame.samples==frames[0].samples,
                "The guest did not receive the loaded game.",false);
            Require(!guest.SetRuralEnabled(true)&&!copy.Towns.RuralEnabled&&host.SetRuralEnabled(true),
                "Rural growth authority did not stay with the host.");
            Wait(()=>copy.Towns.RuralEnabled,"The guest did not receive the host's rural growth change.");
            long steps=water.Steps;
            Wait(()=>water.Steps>steps,"Water stopped after loading an earlier game clock.");
            guest.Sculpt(new TerrainSession.Dab{x=point.X,z=point.Z,radius=60,strength=1,seconds=.1f,mode=BrushMode.Raise});
            guest.FinishSculpt();
            Wait(()=>map.EditCount>0&&copy.EditCount==map.EditCount,"Guest edits stopped working after a reload.");
            foreach(var sample in map.Export())
                Require(Math.Abs(sample.x*TerrainMap.Spacing-point.X)<80,"A delayed guest edit affected the loaded game.");
            UnityEngine.Debug.Log("Save water passed: queued pours, host reload, guest synchronization and clock rewind.");

            void Wait(Func<bool> ready,string message,bool updateHost=true)
            {
                var timer=Stopwatch.StartNew();
                while(!ready()&&timer.ElapsedMilliseconds<6000)
                {
                    host.Pump();guest.Pump();
                    if(updateHost)water.Update();
                    replica.Update();
                    Thread.Sleep(5);
                }
                Require(ready(),message+" "+host.Status+" / "+guest.Status);
            }
        }

        static double Volume(WaterFrame[] frames)
        {
            if(frames.Length!=1||!frames[0].Unpack(out _,out var depth))
                throw new InvalidOperationException("Expected a single water tile.");
            double total=0;
            foreach(float value in depth)total+=value;
            return total*TerrainMap.Spacing*TerrainMap.Spacing;
        }

        static void Require(bool passed,string message)
        {
            if(!passed)throw new InvalidOperationException(message);
        }
    }
}
#endif

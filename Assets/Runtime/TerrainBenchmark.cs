using System;
using System.Collections;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    // Use the same camera and counting rules in the capture player and in
    // the shipped Windows benchmark. No timing includes the site search.
    internal static class TerrainBenchmark
    {
        public static MapPoint Site(TerrainMap terrain)
        {
            var world=terrain.World;
            // A level stretch inside dense woodland, independent of the current
            // renderer. Use the same site for the uncut, edited and reloaded views.
            MapPoint site=default;
            double best=-1;
            for(int j=96;j<WorldAtlas.Size-96;j+=9)
            for(int i=96;i<WorldAtlas.Size-96;i+=9)
            {
                int cell=j*WorldAtlas.Size+i;
                if(terrain.Atlas.Forest[cell]<93)continue;
                double x=(i+.5)*world.CellSize,z=(j+.5)*world.CellSize;
                var p=new MapPoint(x,z);
                if(terrain.Woodland(x,z)<.9f||terrain.Height(p)<15)continue;
                float total=0;
                for(int n=-2;n<=2;n++)
                for(int m=-2;m<=2;m++)
                    total+=terrain.Woodland(x+110*m,z+110*n);
                if(total<22)continue;
                double grade=0;
                for(int s=-3;s<=3;s++)
                    grade=Math.Max(grade,terrain.Gradient(new MapPoint(x+76*s,z)).magnitude);
                if(total-50*grade<=best||grade>.11)continue;
                best=total-50*grade;
                site=p;
            }
            if(best<=0)throw new InvalidOperationException("No forest test site.");
            return site;
        }

        public static IEnumerator Route(TerrainTiles tiles,MapPoint site,Action<MapPoint,float,float,float> Aim)
        {
            Debug.Log($"Forest hardware {SystemInfo.processorType} / {SystemInfo.graphicsDeviceName} / {Screen.width}x{Screen.height} / {QualitySettings.names[QualitySettings.GetQualityLevel()]}");
            for(int run=0;run<3;run++)
            {
                const int steps=480;
                var ms=new double[steps];
                int trees=0,groups=0,shadows=0,triangles=0,draws=0;
                int crowns=0,casters=0,shadowTris=0,shadowPasses=0,stalls=0;
                double previous=Time.realtimeSinceStartupAsDouble;
                for(int frameIndex=0;frameIndex<steps;frameIndex++)
                {
                    float s=frameIndex/(steps-1f);
                    float zoom=Mathf.SmoothStep(0,1,Mathf.Min(s,1-s)*2.75f);
                    Aim(site,45000*Mathf.Pow(58f/45000,zoom),90-66*zoom,90+158*Mathf.SmoothStep(0,1,(s-.38f)*4));
                    yield return null;
                    double now=Time.realtimeSinceStartupAsDouble;
                    ms[frameIndex]=(now-previous)*1000;previous=now;
                    trees=Math.Max(trees,tiles.ForestCount);
                    groups=Math.Max(groups,tiles.ForestGroups);
                    shadows=Math.Max(shadows,tiles.ForestShadows);
                    triangles=Math.Max(triangles,tiles.ForestTriangles);
                    draws=Math.Max(draws,tiles.ForestDraws);
                    crowns=Math.Max(crowns,tiles.CanopyCount);
                    casters=Math.Max(casters,tiles.ForestCasters);
                    shadowTris=Math.Max(shadowTris,tiles.ForestShadowTriangles);
                    if(tiles.ForestCasters>0)shadowPasses++;
                    if(ms[frameIndex]>50)stalls++;
                }
                Array.Sort(ms);
                Debug.Log(FormattableString.Invariant(
                    $"Forest run {run+1} p95={ms[(steps*95/100)-1]:F2} worst={ms[steps-1]:F2} trees={trees} groups={groups} tris={triangles} draws={draws} shadows={shadows} crowns={crowns} casters={casters} shadowTris={shadowTris} shadowFrames={shadowPasses} stallsOver50={stalls}"));
            }
        }
    }

    public sealed partial class TerrainWorkshop
    {
        // Explicit, offline diagnostic for the installed player. The test
        // session and its save stay in memory. No named saves or preferences
        // are read into the test world or overwritten.
        IEnumerator RunTerrainBenchmark(bool dense)
        {
            double deadline=Time.realtimeSinceStartupAsDouble+360;
            var test=BenchmarkWorld(dense);
            while(true)
            {
                try
                {
                    if(Time.realtimeSinceStartupAsDouble>deadline)throw new TimeoutException("Terrain benchmark timed out.");
                    if(!test.MoveNext())break;
                }
                catch(Exception error)
                {
                    Debug.LogException(error);
                    Application.Quit(1);
                    yield break;
                }
                yield return test.Current;
            }
            Debug.Log("Terrain benchmark passed.");
            Application.Quit(0);
        }

        IEnumerator BenchmarkWorld(bool dense)
        {
            yield return null;
            double start=Time.realtimeSinceStartupAsDouble;
            draft=new WorldRecipe{version=20,type="RH",seed=360183,forest=dense?100:50};
            RequestPreview(true);
            while(!PreviewCurrent)
            {
                UpdatePreview();
                if(previewError!=null)throw new InvalidOperationException(previewError);
                yield return null;
            }
            var world=preview.World;
            AcceptWorldPreview();
            while(map?.World!=world)yield return null;
            Debug.Log(FormattableString.Invariant($"Forest generation {world.Recipe.Code} elapsed={Time.realtimeSinceStartupAsDouble-start:F2}s"));
            session.SetSimulationSpeed(0);
            QualitySettings.vSyncCount=0;
            Application.targetFrameRate=-1;
            contours=false;
            SelectArea(null);
            var site=TerrainBenchmark.Site(map);
            MapPoint At(double dx,double dz)=>new(site.X+dx,site.Z+dz);
            if(!session.BuildRoad(RoadRequest.Between(At(-244,0),At(244,0),null,type:RoadType.PavedCounty)))
                throw new InvalidOperationException("The benchmark road did not fit.");
            var lot=At(-56,63);
            map.BeginStroke();
            map.Dab(lot,46,1,2,BrushMode.Flatten,map.Height(lot)-3);
            map.EndStroke();
            float grade=map.Height(lot);
            void Aim(MapPoint p,float distance,float tilt,float angle)
            {
                SetFocus(p.X,p.Z);
                heading=angle;pitch=tilt;range=distance;
            }
            Aim(site,45000,90,0);
            for(int quiet=0;quiet<2;)
            {
                yield return null;
                if(tiles.LastMeshBuildCount!=0){quiet=0;continue;}
                var view=tiles.DiagnosticState(GeometryUtility.CalculateFrustumPlanes(cameraView));
                if(view.pendingTopologyMeshes==0&&view.tiles.Length>0&&
                    !Array.Exists(view.tiles,t=>t.pendingHeightRebuild||t.pendingTreeRebuild))quiet++;
                else quiet=0;
            }
            var route=TerrainBenchmark.Route(tiles,site,Aim);
            while(route.MoveNext())yield return route.Current;
            string saved=map.CreateSave(water.CaptureSave());
            session.LoadSave(TerrainMap.ParseSave(saved,map));
            session.SetSimulationSpeed(0);
            if(map.World.Recipe.Code!=world.Recipe.Code||map.Roads.Roads.Count!=1||
                Math.Abs(map.Height(lot)-grade)>.001f||session.WaterCover(lot))
                throw new InvalidOperationException("The benchmark lot changed on reload.");
            Debug.Log($"Terrain benchmark restored {map.World.Recipe.Code}, one road and graded lot at {grade:F3} m.");
        }
    }
}

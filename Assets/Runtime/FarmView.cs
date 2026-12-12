using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

namespace ProjectCounty.Foundation
{
    internal sealed class FarmView : IDisposable
    {
        readonly TerrainMap map;
        readonly Transform root;
        readonly Material houseMaterial,outlineMaterial;
        readonly MeshFilter outline;
        readonly MeshFilter roadCuts;
        readonly Dictionary<int,MeshFilter> houses=new();
        readonly HashSet<int> dirtyHouses=new();
        readonly List<int> distant=new();
        const int ParcelTileSize=1024;
        readonly Dictionary<Vector2Int,MeshFilter> parcelTiles=new();
        readonly List<Vector2Int> pendingTiles=new();
        readonly HashSet<Vector2Int> dirtyTiles=new();
        readonly List<FarmVertex[]> tileRings=new();
        Vector2Int parcelCenter;
        int parcelRadius=-1;
        MapPoint origin;
        FarmSimulation.Farm hovered;
        GameObject outlineObject;
        bool refresh=true,outlineDirty;
        FarmParcelChange[] previewCuts=Array.Empty<FarmParcelChange>();
        float nextRefresh;
        int knownFarmCount;

        public FarmView(Transform parent,TerrainMap map)
        {
            this.map=map;
            root=new GameObject("Farms").transform;
            root.SetParent(parent,false);
            houseMaterial=new Material(Resources.Load<Shader>("CountyRoad"));
            outlineMaterial=new Material(Resources.Load<Shader>("CountyGuide"));
            outlineObject=new GameObject("Hovered farm boundary",typeof(MeshFilter),typeof(MeshRenderer));
            outlineObject.layer=WorkshopCapture.OverlayLayer;
            outlineObject.transform.SetParent(root,false);
            outlineObject.GetComponent<MeshRenderer>().sharedMaterial=outlineMaterial;
            outline=outlineObject.GetComponent<MeshFilter>();
            outline.sharedMesh=new Mesh{name="Farm property boundary"};
            outlineObject.SetActive(false);
            var cutObject=new GameObject("Proposed field boundaries",typeof(MeshFilter),typeof(MeshRenderer));
            cutObject.layer=WorkshopCapture.OverlayLayer;
            cutObject.transform.SetParent(root,false);
            cutObject.GetComponent<MeshRenderer>().sharedMaterial=outlineMaterial;
            roadCuts=cutObject.GetComponent<MeshFilter>();
            roadCuts.sharedMesh=new Mesh{name="Road field cuts"};
            cutObject.SetActive(false);
            map.Farms.Changed+=FarmChanged;
            map.Farms.LandChanged+=InvalidateParcels;
            map.Farms.Reset+=Reset;
            map.Changed+=TerrainChanged;
        }

        public void Update(MapPoint next,MapPoint focus,float range,FarmSimulation.Farm hover,bool showParcels=false)
        {
            bool moved=next.X!=origin.X||next.Z!=origin.Z;
            if(moved)
                foreach(var tile in parcelTiles.Values)
                    if(tile)tile.transform.localPosition+=origin.RelativeTo(next);
            origin=next;
            SyncParcels(focus,range,showParcels);
            if(moved&&previewCuts.Length>0)BuildRoadCuts();
            if(hovered!=hover){hovered=hover;outlineDirty=true;}
            if(refresh||moved||Time.unscaledTime>=nextRefresh)
            {
                refresh=false;nextRefresh=Time.unscaledTime+.45f;
                SyncHouses(focus,range);
            }
            foreach(int id in dirtyHouses)
                if(houses.TryGetValue(id,out var view)&&map.Farms.Farms.TryGetValue(id,out var farm))BuildHouse(view,farm);
            dirtyHouses.Clear();
            if(!outlineDirty&&!moved)return;
            outlineDirty=false;
            outlineObject.SetActive(hovered!=null);
            if(hovered!=null)BuildOutline(hovered);
        }

        static Vector2Int TileAt(MapPoint p)=>new((int)(p.X/ParcelTileSize),(int)(p.Z/ParcelTileSize));

        void SyncParcels(MapPoint focus,float range,bool visible)
        {
            if(!visible||range>10500||!map.Farms.HasPlots)
            {
                if(parcelRadius>=0)ClearParcels();
                return;
            }
            var center=TileAt(focus);
            int radius=Mathf.CeilToInt(range*1.4f/ParcelTileSize)+1;
            if(center!=parcelCenter||radius!=parcelRadius)
            {
                parcelCenter=center;parcelRadius=radius;
                pendingTiles.Clear();
                foreach(var key in parcelTiles.Keys)
                    if(Math.Abs(key.x-center.x)>radius||Math.Abs(key.y-center.y)>radius)pendingTiles.Add(key);
                foreach(var key in pendingTiles)
                {
                    if(parcelTiles[key])DestroyHouse(parcelTiles[key]);
                    parcelTiles.Remove(key);
                    dirtyTiles.Remove(key);
                }
                pendingTiles.Clear();
                for(int z=-radius;z<=radius;z++)
                for(int x=-radius;x<=radius;x++)
                {
                    var key=center+new Vector2Int(x,z);
                    if(!parcelTiles.ContainsKey(key)||dirtyTiles.Contains(key))pendingTiles.Add(key);
                }
                pendingTiles.Sort((a,b)=>(b-center).sqrMagnitude.CompareTo((a-center).sqrMagnitude));
            }

            // Nearest first. Bound empty spatial queries and upload at most one mesh per frame.
            for(int i=0;i<24&&pendingTiles.Count>0;i++)
            {
                var key=pendingTiles[^1];
                pendingTiles.RemoveAt(pendingTiles.Count-1);
                dirtyTiles.Remove(key);
                double x=key.x*ParcelTileSize,z=key.y*ParcelTileSize;
                tileRings.Clear();
                foreach(var plot in map.Farms.PlotsIn(x,z,x+ParcelTileSize,z+ParcelTileSize))
                    if(TileAt(plot.Center)==key)
                        foreach(var ring in plot.Rings)tileRings.Add(ring.points);
                parcelTiles.TryGetValue(key,out var tile);
                if(tileRings.Count==0)
                {
                    if(tile)DestroyHouse(tile);
                    parcelTiles[key]=null;
                    continue;
                }
                if(!tile)
                {
                    var obj=new GameObject("Farm parcel boundaries",typeof(MeshFilter),typeof(MeshRenderer));
                    obj.layer=WorkshopCapture.OverlayLayer;
                    obj.transform.SetParent(root,false);
                    var renderer=obj.GetComponent<MeshRenderer>();
                    renderer.sharedMaterial=outlineMaterial;
                    renderer.sortingOrder=-1; // Keep hover and road-cut highlights above the parcel layer.
                    tile=parcelTiles[key]=obj.GetComponent<MeshFilter>();
                    tile.sharedMesh=new Mesh{name="Farm parcels"};
                }
                tile.transform.localPosition=Vector3.zero;
                BuildLines(tile.sharedMesh,tileRings,new Color32(255,185,68,190),null);
                break;
            }
        }

        void InvalidateParcels(TerrainMap.SampleArea area)
        {
            if(parcelRadius<0)return;
            // A plot is owned by its center tile, even when its edges cross tile boundaries.
            const double scale=TerrainMap.Spacing/ParcelTileSize;
            int left=Math.Max(parcelCenter.x-parcelRadius,(int)(area.MinX*scale)-1);
            int right=Math.Min(parcelCenter.x+parcelRadius,(int)(area.MaxX*scale)+1);
            int bottom=Math.Max(parcelCenter.y-parcelRadius,(int)(area.MinZ*scale)-1);
            int top=Math.Min(parcelCenter.y+parcelRadius,(int)(area.MaxZ*scale)+1);
            for(int z=bottom;z<=top;z++)
            for(int x=left;x<=right;x++)
            {
                var key=new Vector2Int(x,z);
                if(parcelTiles.ContainsKey(key)&&dirtyTiles.Add(key))pendingTiles.Add(key);
            }
        }

        void ClearParcels()
        {
            foreach(var tile in parcelTiles.Values)if(tile)DestroyHouse(tile);
            parcelTiles.Clear();pendingTiles.Clear();dirtyTiles.Clear();tileRings.Clear();
            parcelRadius=-1;
        }

        void SyncHouses(MapPoint focus,float range)
        {
            const double limit=15000;
            double radius=Math.Clamp(range*1.4+500,1500,limit);
            knownFarmCount=map.Farms.Farms.Count;
            distant.Clear();
            foreach(var (id,view) in houses)
            {
                var farm=map.Farms.Farms[id];
                if(!Near(farm)){distant.Add(id);continue;}
                view.transform.localPosition=farm.Home.RelativeTo(origin);
            }
            foreach(int id in distant)
            {
                DestroyHouse(houses[id]);
                houses.Remove(id);
            }
            if(range>limit)return;
            int loaded=0;
            foreach(var farm in map.Farms.Farms.Values)
            {
                if(!Near(farm)||houses.ContainsKey(farm.Id))continue;
                if(loaded==4){refresh=true;break;}
                loaded++;
                var house=new GameObject("Farmhouse "+farm.Id,typeof(MeshFilter),typeof(MeshRenderer));
                house.transform.SetParent(root,false);
                house.transform.localPosition=farm.Home.RelativeTo(origin);
                house.GetComponent<MeshRenderer>().sharedMaterial=houseMaterial;
                var view=house.GetComponent<MeshFilter>();
                view.sharedMesh=new Mesh{name="Farmhouse"};
                houses.Add(farm.Id,view);
                BuildHouse(view,farm);
            }

            bool Near(FarmSimulation.Farm farm)=>range<=limit&&Math.Abs(farm.Home.X-focus.X)<=radius&&Math.Abs(farm.Home.Z-focus.Z)<=radius;
        }

        void BuildHouse(MeshFilter view,FarmSimulation.Farm farm)
        {
            var vertices=new List<Vector3>();
            var colors=new List<Color>();
            var triangles=new List<int>();
            Quaternion rotation=Quaternion.Euler(0,farm.Heading,0);
            float ground=map.Height(farm.Home);
            Color wall=new(.88f,.82f,.65f),roof=new(.44f,.21f,.15f),window=new(.20f,.30f,.34f);
            const float width=4.4f,depth=3.5f,top=3.8f,peak=5.8f;
            Vector3 At(float x,float y,float z)=>rotation*new Vector3(x,y,z)+Vector3.up*ground;
            Quad(At(-width,-.6f,depth),At(width,-.6f,depth),At(width,top,depth),At(-width,top,depth),wall);
            Quad(At(-width,-.6f,-depth),At(width,-.6f,-depth),At(width,top,-depth),At(-width,top,-depth),wall*.86f);
            Quad(At(width,-.6f,-depth),At(width,-.6f,depth),At(width,top,depth),At(width,top,-depth),wall*.73f);
            Quad(At(-width,-.6f,-depth),At(-width,-.6f,depth),At(-width,top,depth),At(-width,top,-depth),wall*.90f);
            Face(At(-width,top,depth),At(width,top,depth),At(0,peak,depth),wall);
            Face(At(-width,top,-depth),At(width,top,-depth),At(0,peak,-depth),wall*.86f);
            Quad(At(-4.7f,top,3.8f),At(0,peak,3.8f),At(0,peak,-3.8f),At(-4.7f,top,-3.8f),roof);
            Quad(At(4.7f,top,3.8f),At(0,peak,3.8f),At(0,peak,-3.8f),At(4.7f,top,-3.8f),roof*.82f);
            Quad(At(-.56f,0,3.53f),At(.56f,0,3.53f),At(.56f,2.16f,3.53f),At(-.56f,2.16f,3.53f),roof*.81f);
            foreach(float x in new[]{-2.55f,2.55f})
                Quad(At(x-.60f,1.25f,3.54f),At(x+.60f,1.25f,3.54f),At(x+.60f,2.33f,3.54f),At(x-.60f,2.33f,3.54f),window);
            new PropertyDetails(map,farm.Home,rotation,ground,width,depth,null,At,Quad,Face)
                .Draw(peak,false,false,vertices,colors,triangles);
            for(int z=4;z<22;z+=3)
                Quad(Track(-1.65f,z),Track(1.65f,z),Track(1.65f,z+3),Track(-1.65f,z+3),new Color(.48f,.40f,.30f,.72f));
            var mesh=view.sharedMesh;
            mesh.Clear();mesh.SetVertices(vertices);mesh.SetColors(colors);mesh.SetTriangles(triangles,0);

            Vector3 Track(float x,float z)
            {
                Vector3 local=rotation*new Vector3(x,0,z);
                local.y=map.Height(new MapPoint(farm.Home.X+local.x,farm.Home.Z+local.z))+.09f;
                return local;
            }

            void Face(Vector3 a,Vector3 b,Vector3 c,Color color)
            {
                int index=vertices.Count;
                vertices.Add(a);vertices.Add(b);vertices.Add(c);
                colors.Add(color);colors.Add(color);colors.Add(color);
                triangles.Add(index);triangles.Add(index+1);triangles.Add(index+2);
            }

            void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Color color)
            {
                int i=vertices.Count;
                Face(a,b,c,color);
                vertices.Add(d);colors.Add(color);
                triangles.Add(i);triangles.Add(i+2);triangles.Add(i+3);
            }
        }

        void BuildOutline(FarmSimulation.Farm farm)
        {
            var rings=new List<FarmVertex[]>();
            foreach(var plot in farm.Fields)
                foreach(var ring in plot.Rings)rings.Add(ring.points);
            double x=farm.Home.X,z=farm.Home.Z,half=FarmSimulation.YardHalf;
            rings.Add(new[]{new FarmVertex(x-half,z-half),new FarmVertex(x+half,z-half),
                new FarmVertex(x+half,z+half),new FarmVertex(x-half,z+half)});
            BuildLines(outline.sharedMesh,rings,new Color32(255,238,169,235),farm);
        }

        internal void PreviewRoad(RoadNetwork.Path path)
        {
            if(path==null&&previewCuts.Length==0)return;
            previewCuts=path==null?Array.Empty<FarmParcelChange>():map.Farms.PlanCuts(path);
            BuildRoadCuts();
        }

        void BuildRoadCuts()
        {
            var rings=new List<FarmVertex[]>();
            foreach(var change in previewCuts)
                foreach(var parcel in change.parcels)
                    foreach(var ring in parcel.rings)rings.Add(ring.points);
            roadCuts.gameObject.SetActive(rings.Count>0);
            if(rings.Count>0)BuildLines(roadCuts.sharedMesh,rings,new Color32(255,158,49,245),null);
        }

        void BuildLines(Mesh mesh,IEnumerable<FarmVertex[]> rings,Color32 color,FarmSimulation.Farm farm)
        {
            var points=new List<Vector3>();
            var indices=new List<int>();
            var colors=new List<Color32>();
            foreach(var ring in rings)
            {
                for(int i=0,j=ring.Length-1;i<ring.Length;j=i++)
                {
                    var a=ring[j];var b=ring[i];
                    Edge(a.x,a.z,b.x,b.z);
                }
            }
            mesh.Clear();mesh.indexFormat=points.Count>65535?IndexFormat.UInt32:IndexFormat.UInt16;
            mesh.SetVertices(points);mesh.SetColors(colors);mesh.SetIndices(indices,MeshTopology.Lines,0);

            void Edge(double x0,double z0,double x1,double z1)
            {
                const float raise=.8f;
                double dx=x1-x0,dz=z1-z0,length=Math.Sqrt(dx*dx+dz*dz);
                if(length<.004)return;
                int parts=Math.Max(1,(int)Math.Ceiling(length/13));
                double nx=dz/length*.35,nz=dx/length*.35;
                for(int i=0;i<parts;i++)
                {
                    double x=x0+dx*(i+.5)/parts,z=z0+dz*(i+.5)/parts;
                    if(farm!=null&&map.Farms.At(new MapPoint(x+nx,z-nz))==farm&&
                        map.Farms.At(new MapPoint(x-nx,z+nz))==farm)continue;
                    SegmentEnd(i);SegmentEnd(i+1);
                }

                void SegmentEnd(int step)
                {
                    var point=new MapPoint(x0+dx*step/parts,z0+dz*step/parts);
                    indices.Add(points.Count);
                    points.Add(point.RelativeTo(origin,map.Height(point)+raise));colors.Add(color);
                }
            }
        }

        void FarmChanged(FarmSimulation.Farm farm,FarmParcel[] added)
        {
            if(knownFarmCount!=map.Farms.Farms.Count)refresh=true;
            if(hovered==farm)outlineDirty=true;
        }

        void TerrainChanged(TerrainMap.SampleArea area)
        {
            InvalidateParcels(area);
            foreach(int id in houses.Keys)
            {
                var home=map.Farms.Farms[id].Home;
                if(area.Overlaps((int)(home.X/TerrainMap.Spacing)-2,(int)(home.Z/TerrainMap.Spacing)-2,4))
                    dirtyHouses.Add(id);
            }
            outlineDirty=hovered!=null;
        }

        static void DestroyHouse(MeshFilter house)
        {
            Object.Destroy(house.sharedMesh);Object.Destroy(house.gameObject);
        }

        void Reset()
        {
            ClearParcels();
            foreach(var house in houses.Values)DestroyHouse(house);
            houses.Clear();dirtyHouses.Clear();
            hovered=null;outlineObject.SetActive(false);
            PreviewRoad(null);
            refresh=true;
        }

        public void Dispose()
        {
            map.Farms.Changed-=FarmChanged;
            map.Farms.LandChanged-=InvalidateParcels;
            map.Farms.Reset-=Reset;
            map.Changed-=TerrainChanged;
            Reset();
            Object.Destroy(outline.sharedMesh);
            Object.Destroy(roadCuts.sharedMesh);
            Object.Destroy(houseMaterial);Object.Destroy(outlineMaterial);Object.Destroy(root.gameObject);
        }
    }
}

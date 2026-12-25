using System;
using System.Collections.Generic;
using UnityEngine;
using Object=UnityEngine.Object;

namespace ProjectCounty.Foundation
{
    public sealed partial class TownView : IDisposable
    {
        static readonly Color[] Walls={new(.74f,.67f,.51f),new(.68f,.74f,.73f),new(.70f,.52f,.41f),
            new(.83f,.80f,.71f),new(.52f,.61f,.55f),new(.55f,.64f,.71f),new(.63f,.38f,.29f)};
        static readonly Color[] Roofs={new(.40f,.23f,.17f),new(.22f,.30f,.33f),new(.38f,.39f,.32f),
            new(.28f,.26f,.24f),new(.44f,.37f,.29f)};
        static readonly Color Glass=new(.18f,.26f,.33f);
        readonly TerrainMap map;
        readonly Transform root;
        readonly Material material,parcelMaterial;
        readonly MeshFilter parcelLines;
        const int BuildingsPerMesh=24;
        sealed class BuildingChunk
        {
            public MeshFilter Filter;
            public readonly (RanchSpec design,Transform node)[] Ranches=new (RanchSpec,Transform)[BuildingsPerMesh];

            public void RemoveRanch(int slot)
            {
                var node=Ranches[slot].node;
                if(!node)return;
                node.gameObject.SetActive(false);
                Object.Destroy(node.gameObject);
                Ranches[slot]=default;
            }
            public readonly (Vector3[] vertices,Color[] colors,int[] triangles)[] Homes=new (Vector3[],Color[],int[])[BuildingsPerMesh];
        }
        readonly Dictionary<int,(TownSimulation.Town town,Transform root)> townRoots=new();
        readonly Dictionary<(int town,int chunk),BuildingChunk> meshes=new();
        readonly Dictionary<(int town,int chunk),uint> dirty=new();
        readonly List<Vector3> vertices=new();
        readonly List<Color> colors=new();
        readonly List<int> triangles=new();
        MapPoint origin;
        int outlinedTown;
        JurisdictionMap.Area outlinedLimits;
        // Both city lots and rural properties occupy one slot per land claim.
        // Later construction on either side can append without moving other slots.
        readonly List<TownSimulation.Claim> outlinedClaims=new();
        const int ParcelsPerMesh=12;
        readonly List<MeshFilter> outlineChunks=new();
        readonly Dictionary<int,Vector3[]> outlineGeometry=new();
        readonly Queue<int> pendingOutlines=new();
        readonly HashSet<int> queuedOutlines=new();
        internal int LastOutlineParcelsBuilt {get;private set;}
        internal int OutlineParcelCount=>outlineGeometry.Count;

        public TownView(Transform parent,TerrainMap map,GameObject towerPrefab=null)
        {
            this.map=map;
            this.towerPrefab=towerPrefab;
            root=new GameObject("Town buildings").transform;
            root.SetParent(parent,false);
            material=new Material(Resources.Load<Shader>("CountyRoad"));
            parcelMaterial=new Material(Resources.Load<Shader>("CountyGuide"));
            var outlines=new GameObject("City parcel boundaries",typeof(MeshFilter),typeof(MeshRenderer));
            outlines.layer=WorkshopCapture.OverlayLayer;
            outlines.transform.SetParent(root,false);
            outlines.GetComponent<MeshRenderer>().sharedMaterial=parcelMaterial;
            parcelLines=outlines.GetComponent<MeshFilter>();
            parcelLines.sharedMesh=new Mesh{name="City parcels"};
            parcelLines.sharedMesh.MarkDynamic();
            outlineChunks.Add(parcelLines);
            outlines.SetActive(false);
            map.Towns.Changed+=Mark;
            map.Towns.RuralAdded+=RuralAdded;
            map.Towns.WorkplaceAdded+=AddWorkplace;
            map.Towns.Reset+=Reload;
            map.Changed+=TerrainChanged;
            Reload();
        }

        public void Update(MapPoint next,int selectedTown,float range,MapPoint focus)
        {
            bool moved=origin.X!=next.X||origin.Z!=next.Z;
            origin=next;
            if(moved)
            {
                foreach(var (town,node) in townRoots.Values)node.localPosition=town.Center.RelativeTo(origin);
                foreach(var (site,node,_) in workplaces)node.localPosition=site.Point.RelativeTo(origin,node.localPosition.y);
            }
            SyncRural(focus,range,moved);
            // Leave distant dirty chunks queued until their town comes into view.
            (int town,int chunk)? visible=null;
            foreach(var key in dirty.Keys)
                if(key.town<0||townRoots.TryGetValue(key.town,out var town)&&town.town.Near(focus,range*2+1000))
                {visible=key;break;}
            if(visible.HasValue)
            {
                var key=visible.Value;
                if(key.town<0)
                {
                    var site=ruralViews[key.town];
                    Build(key,site.Root,site.Center,site.Property.homes,site.Claims);
                }
                else
                {
                    var (city,parent)=townRoots[key.town];
                    Build(key,parent,city.Center,city.Homes,city.Claims);
                }
            }
            int active=range<=2600?selectedTown:0;
            if(active<0&&!ruralViews.ContainsKey(active))active=0;
            if(active!=outlinedTown)
            {
                ResetOutlines();
                outlinedTown=active;
                if(active<0)AddOutline(ruralViews[active].Claims[0]);
                else if(map.Towns.Towns.TryGetValue(active,out var newlySelected))
                {
                    IncludeRuralOutlines(newlySelected.Limits);
                    foreach(var claim in newlySelected.Claims)AddOutline(claim);
                }
            }
            parcelLines.gameObject.SetActive(active!=0);
            LastOutlineParcelsBuilt=0;
            if(active!=0)
            {
                var selected=active<0?null:map.Towns.Towns.GetValueOrDefault(active);
                if(active>0&&selected==null)return;
                if(selected!=null&&selected.Limits!=outlinedLimits)IncludeRuralOutlines(selected.Limits);
                MapPoint center=active<0?ruralViews[active].Center:selected.Center;
                parcelLines.transform.localPosition=center.RelativeTo(origin);
                if(pendingOutlines.Count>0)
                {
                    int index=pendingOutlines.Dequeue();
                    queuedOutlines.Remove(index);
                    BuildParcelLines(center,outlinedClaims[index].Home,index);
                    LastOutlineParcelsBuilt=1;
                }
            }
        }

        void AddOutline(TownSimulation.Claim claim)
        {
            QueueOutline(outlinedClaims.Count);
            outlinedClaims.Add(claim);
        }

        void QueueOutline(int index)
        {
            if(queuedOutlines.Add(index))pendingOutlines.Enqueue(index);
        }

        void ResetOutlines()
        {
            pendingOutlines.Clear();queuedOutlines.Clear();outlineGeometry.Clear();
            outlinedClaims.Clear();outlinedRural.Clear();outlinedLimits=null;
            foreach(var filter in outlineChunks)filter.sharedMesh.Clear();
            outlinedTown=0;
        }

        void RemoveChunk(int town,int chunk)
        {
            if(meshes.Remove((town,chunk),out var old))
            {
                for(int slot=0;slot<BuildingsPerMesh;slot++)old.RemoveRanch(slot);
                if(old.Filter)
                {
                    old.Filter.gameObject.SetActive(false);
                    Object.Destroy(old.Filter.sharedMesh);
                    Object.Destroy(old.Filter.gameObject);
                }
            }
            dirty.Remove((town,chunk));
        }

        void MarkAcquisition(TownSimulation.Town town)
        {
            var decision=town.LastDecision;
            int count=town.Homes.Count;
            if(decision.demolishedLots is {Length:1} cleared)
            {
                // A demolition fills the gap with the last building. Drop the
                // old tail slot from any pending frame-by-frame mesh updates.
                int end=count/BuildingsPerMesh;
                int slots=count%BuildingsPerMesh;
                if(slots==0)RemoveChunk(town.Id,end);
                else
                {
                    var key=(town.Id,end);
                    dirty[key]=dirty.GetValueOrDefault(key)&((1u<<slots)-1);
                    QueueHome(town.Id,count-1);
                }
                if(cleared[0]<count)QueueHome(town.Id,cleared[0]);
                if(outlinedTown==town.Id)ResetOutlines();
            }
            if(decision.trimmedLots==null)return;
            foreach(int index in decision.trimmedLots)
            {
                if(index>=count)continue; // A trimmed tail moved into the cleared slot.
                QueueHome(town.Id,index);
                if(outlinedTown!=town.Id)continue;
                var claim=town.Claims[index];
                int slot=outlinedClaims.FindIndex(c=>c.Home.x==claim.Home.x&&c.Home.z==claim.Home.z);
                if(slot<0)continue;
                outlinedClaims[slot]=claim;
                QueueOutline(slot);
            }
        }

        void Mark(TownSimulation.Town town)
        {
            string action=town.LastDecision.action;
            bool known=townRoots.TryGetValue(town.Id,out var view);
            bool same=known&&ReferenceEquals(town,view.town);
            if(!same)
            {
                if(!known)
                {
                    var node=new GameObject(town.Name).transform;
                    node.SetParent(root,false);
                    node.localPosition=town.Center.RelativeTo(origin);
                    view=(town,node);
                }
                else
                {
                    int previous=(view.town.Homes.Count+BuildingsPerMesh-1)/BuildingsPerMesh;
                    int current=(town.Homes.Count+BuildingsPerMesh-1)/BuildingsPerMesh;
                    for(int i=current;i<previous;i++)RemoveChunk(town.Id,i);
                }
                townRoots[town.Id]=(town,view.root);
                for(int i=0;i<town.Homes.Count;i+=BuildingsPerMesh)
                    dirty[(town.Id,i/BuildingsPerMesh)]=(1u<<Math.Min(BuildingsPerMesh,town.Homes.Count-i))-1;
            }
            else if(action=="Built home"||action=="Added density")QueueHome(town.Id,town.LastDecision.homeIndex);
            else if(action=="Opened street")MarkAcquisition(town);
            if(town.Id==outlinedTown)
            {
                if(!same)ResetOutlines();
                else if(action=="Built home")AddOutline(town.Claims[town.LastDecision.homeIndex]);
            }
        }

        void BuildParcelLines(MapPoint center,TownHome home,int index)
        {
            vertices.Clear();
            if(home.parcel?.boundary is {Length:>0} rings)
            {
                foreach(var ring in rings)
                {
                    var points=ring.points;
                    for(int i=0,j=points.Length-1;i<points.Length;j=i++)
                    {
                        var a=points[j];var b=points[i];
                        double dx=b.x-a.x,dz=b.z-a.z;
                        int segments=Math.Max(1,(int)Math.Ceiling(Math.Sqrt(dx*dx+dz*dz)/7));
                        var previous=a.Point.RelativeTo(center,map.Height(a.Point)+.35f);
                        for(int step=1;step<=segments;step++)
                        {
                            double t=step/(double)segments;
                            var p=new MapPoint(a.x+dx*t,a.z+dz*t);
                            var current=p.RelativeTo(center,map.Height(p)+.35f);
                            vertices.Add(previous);vertices.Add(current);
                            previous=current;
                        }
                    }
                }
            }
            outlineGeometry[index]=vertices.ToArray();
            int chunk=index/ParcelsPerMesh;
            while(outlineChunks.Count<=chunk)
            {
                var obj=new GameObject("Parcel outlines",typeof(MeshFilter),typeof(MeshRenderer));
                obj.layer=WorkshopCapture.OverlayLayer;
                obj.transform.SetParent(parcelLines.transform,false);
                obj.GetComponent<MeshRenderer>().sharedMaterial=parcelMaterial;
                var filter=obj.GetComponent<MeshFilter>();
                filter.sharedMesh=new Mesh{name="Parcel outlines"};
                filter.sharedMesh.MarkDynamic();
                outlineChunks.Add(filter);
            }
            vertices.Clear();colors.Clear();triangles.Clear();
            for(int i=chunk*ParcelsPerMesh;i<(chunk+1)*ParcelsPerMesh;i++)
                if(outlineGeometry.TryGetValue(i,out var segment))vertices.AddRange(segment);
            Color tint=new(.55f,1f,.89f,.80f);
            for(int i=0;i<vertices.Count;i++){colors.Add(tint);triangles.Add(i);}
            var mesh=outlineChunks[chunk].sharedMesh;
            mesh.Clear();
            mesh.indexFormat=vertices.Count>65535?UnityEngine.Rendering.IndexFormat.UInt32:UnityEngine.Rendering.IndexFormat.UInt16;
            mesh.SetVertices(vertices);mesh.SetColors(colors);mesh.SetIndices(triangles,MeshTopology.Lines,0);
        }

        void TerrainChanged(TerrainMap.SampleArea area)
        {
            foreach(var (key,site) in ruralViews)
            {
                var b=site.Claims[0].Bounds.Expanded(2*TerrainMap.Spacing).Samples;
                if(b.MinX>area.MaxX||b.MaxX<area.MinX||b.MinZ>area.MaxZ||b.MaxZ<area.MinZ)continue;
                if(key==outlinedTown)QueueOutline(0);
                for(int i=0;i<site.Claims.Length;i++)QueueHome(key,i);
            }
            foreach(var (site,node,plaza) in workplaces)
            {
                int pad=1+Mathf.CeilToInt((site.parcel.buildingWidth+site.parcel.buildingDepth)*.5f/(float)TerrainMap.Spacing);
                if(area.Overlaps((int)(site.x/TerrainMap.Spacing)-pad,(int)(site.z/TerrainMap.Spacing)-pad,pad*2))
                    SetWorkplaceGrade(site,node,plaza);
            }
            if(outlinedTown>0)
                for(int i=0;i<outlinedClaims.Count;i++)
                {
                    var b=outlinedClaims[i].Bounds.Samples;
                    if(b.MinX<=area.MaxX+1&&b.MaxX>=area.MinX-1&&b.MinZ<=area.MaxZ+1&&b.MaxZ>=area.MinZ-1)
                        QueueOutline(i);
                }
            foreach(var town in map.Towns.Towns.Values)
            {
                for(int i=0;i<town.Homes.Count;i++)
                {
                    var home=town.Homes[i];
                    int x=(int)(home.x/TerrainMap.Spacing),z=(int)(home.z/TerrainMap.Spacing);
                    float radius=((home.parcel?.buildingDepth??0)+(home.parcel?.buildingWidth??0))*.5f+42;
                    int pad=1+Mathf.CeilToInt(radius/(float)TerrainMap.Spacing);
                    var bounds=town.Claims[i].Bounds.Expanded(TerrainMap.Spacing).Samples;
                    if(area.Overlaps(x-pad,z-pad,2*pad)||
                        (bounds.MinX<=area.MaxX&&bounds.MaxX>=area.MinX&&bounds.MinZ<=area.MaxZ&&bounds.MaxZ>=area.MinZ))
                        QueueHome(town.Id,i);
                }
            }
        }

        void QueueHome(int town,int index)
        {
            var key=(town,index/BuildingsPerMesh);
            dirty[key]=dirty.GetValueOrDefault(key)|(1u<<(index%BuildingsPerMesh));
        }

        void Build((int town,int chunk) key,Transform parent,MapPoint center,
            IReadOnlyList<TownHome> homes,IReadOnlyList<TownSimulation.Claim> claims)
        {
            if(!meshes.TryGetValue(key,out var view))meshes.Add(key,view=new BuildingChunk());
            uint pending=dirty[key];
            int slot=0;
            while((pending&(1u<<slot))==0)slot++;
            int first=key.chunk*BuildingsPerMesh,index=first+slot;
            vertices.Clear();colors.Clear();triangles.Clear();
            House(homes[index],center,index+Math.Abs(key.town),claims[index],parent,view,slot,claims[index].Rural?.lanes[index]);
            view.Homes[slot]=(vertices.ToArray(),colors.ToArray(),triangles.ToArray());
            pending&=~(1u<<slot);
            // Keep the current mesh visible while a newly loaded or edited batch is prepared.
            if(pending!=0)
            {
                dirty[key]=pending;
                return;
            }

            vertices.Clear();colors.Clear();triangles.Clear();
            int count=Math.Min(BuildingsPerMesh,homes.Count-first);
            for(int i=0;i<count;i++)
            {
                var home=view.Homes[i];
                int offset=vertices.Count;
                vertices.AddRange(home.vertices);colors.AddRange(home.colors);
                foreach(int triangle in home.triangles)triangles.Add(offset+triangle);
            }
            for(int i=count;i<BuildingsPerMesh;i++)view.RemoveRanch(i);
            Array.Clear(view.Homes,count,BuildingsPerMesh-count);
            UploadHomes(view,parent,key.chunk+1);
            dirty.Remove(key);
        }

        void UploadHomes(BuildingChunk view,Transform parent,int number)
        {
            if(!view.Filter)
            {
                var item=new GameObject("Homes "+number,typeof(MeshFilter),typeof(MeshRenderer));
                item.transform.SetParent(parent,false);
                item.GetComponent<MeshRenderer>().sharedMaterial=material;
                view.Filter=item.GetComponent<MeshFilter>();
                view.Filter.sharedMesh=new Mesh{name=parent.name+" homes"};
                view.Filter.sharedMesh.MarkDynamic();
            }
            var mesh=view.Filter.sharedMesh;
            mesh.Clear();
            mesh.indexFormat=vertices.Count>65535?UnityEngine.Rendering.IndexFormat.UInt32:UnityEngine.Rendering.IndexFormat.UInt16;
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            mesh.SetTriangles(triangles,0);
        }

        void House(TownHome home,MapPoint origin,int variant,TownSimulation.Claim claim,
            Transform parent,BuildingChunk chunk,int slot,RuralLane lane)
        {
            uint seed=PropertyDetails.Seed(home.Point);
            Color wall=Walls[seed%Walls.Length],roof=Roofs[(seed>>8)%Roofs.Length];
            bool duplex=home.type==HousingType.Duplex;
            float width=duplex?4.3f:3.2f+variant%3*.36f,depth=3.6f+variant%2*.52f;
            float top=(duplex?4.4f:3.6f)+variant%3*.35f,peak=top+1.6f;
            bool hasParcel=home.parcel?.boundary is {Length:>0};
            if(hasParcel)
            {
                // Leave the eaves inside the footprint used for parcel fitting.
                width=home.parcel.buildingWidth*.5f-.28f;depth=home.parcel.buildingDepth*.5f-.28f;
                top=Mathf.Max(3,home.parcel.stories*2.72f);
                peak=top+1.45f;
            }
            Vector3 location=home.Point.RelativeTo(origin,map.Height(home.Point)+.16f);
            Quaternion turn=Quaternion.Euler(0,home.heading,0);
            var ranch=SeatRanch(home,parent,chunk,slot,turn,ref location);
            if(ranch!=null){width=ranch.Width*.5f;depth=ranch.Depth*.5f;}
            Vector3 At(float x,float y,float z)=>location+turn*new Vector3(x,y,z);
            if(hasParcel)
                new PropertyDetails(map,home.Point,turn,location.y,width,depth,claim,At,Quad,Triangle)
                    .Draw(peak,duplex,home.type is HousingType.Apartment or HousingType.Skyscraper,vertices,colors,triangles,ranch,lane);
            if(ranch!=null)return;
            if(home.type is HousingType.Apartment or HousingType.Skyscraper)
            {
                Building();
                return;
            }
            Quad(At(-width,-.8f,depth),At(width,-.8f,depth),At(width,top,depth),At(-width,top,depth),wall);
            Quad(At(-width,-.8f,-depth),At(width,-.8f,-depth),At(width,top,-depth),At(-width,top,-depth),wall*.86f);
            Quad(At(width,-.8f,-depth),At(width,-.8f,depth),At(width,top,depth),At(width,top,-depth),wall*.73f);
            Quad(At(-width,-.8f,-depth),At(-width,-.8f,depth),At(-width,top,depth),At(-width,top,-depth),wall*.90f);
            Triangle(At(-width,top,depth),At(width,top,depth),At(0,peak,depth),wall);
            Triangle(At(-width,top,-depth),At(width,top,-depth),At(0,peak,-depth),wall*.86f);
            Quad(At(-width-.25f,top,depth+.24f),At(0,peak,depth+.24f),At(0,peak,-depth-.24f),At(-width-.25f,top,-depth-.24f),roof);
            Quad(At(width+.25f,top,depth+.24f),At(0,peak,depth+.24f),At(0,peak,-depth-.24f),At(width+.25f,top,-depth-.24f),roof*.80f);
            if(duplex){Door(-1.1f);Door(1.1f);}
            else Door(0);
            for(int side=-1;side<=1;side+=2)
            {
                float x=side*(duplex?Mathf.Min(width-.6f,2.8f):width*.58f);
                Quad(At(x-.52f,1.32f,depth+.026f),At(x+.52f,1.32f,depth+.026f),
                    At(x+.52f,2.36f,depth+.026f),At(x-.52f,2.36f,depth+.026f),Glass);
                for(int floor=0;floor<(hasParcel?home.parcel.stories:1);floor++)
                {
                    float y=1.05f+floor*2.72f;
                    float sx=side*(width+.03f),z=side*depth*.48f;
                    Quad(At(sx,y,z-.63f),At(sx,y,z+.63f),At(sx,y+1.2f,z+.63f),At(sx,y+1.2f,z-.63f),Glass*.84f);
                    Quad(At(x-.6f,y,-depth-.03f),At(x+.6f,y,-depth-.03f),
                        At(x+.6f,y+1.2f,-depth-.03f),At(x-.6f,y+1.2f,-depth-.03f),Glass);
                    if(floor>0)Quad(At(x-.6f,y,depth+.03f),At(x+.6f,y,depth+.03f),
                        At(x+.6f,y+1.2f,depth+.03f),At(x-.6f,y+1.2f,depth+.03f),Glass);
                }
            }

            void Door(float x)=>Quad(At(x-.46f,.06f,depth+.025f),At(x+.46f,.06f,depth+.025f),
                At(x+.46f,2.12f,depth+.025f),At(x-.46f,2.12f,depth+.025f),roof);

            void Building()
            {
                bool tower=home.type==HousingType.Skyscraper;
                int floors=tower?10+variant%4:3+variant%2;
                if(!hasParcel)width=depth=4.2f;
                top=floors*3f;
                Color exterior=tower?new Color(.55f,.65f,.68f):wall;
                Quad(At(-width,-.8f,depth),At(width,-.8f,depth),At(width,top,depth),At(-width,top,depth),exterior);
                Quad(At(-width,-.8f,-depth),At(width,-.8f,-depth),At(width,top,-depth),At(-width,top,-depth),exterior*.85f);
                Quad(At(width,-.8f,-depth),At(width,-.8f,depth),At(width,top,depth),At(width,top,-depth),exterior*.72f);
                Quad(At(-width,-.8f,-depth),At(-width,-.8f,depth),At(-width,top,depth),At(-width,top,-depth),exterior*.90f);
                Quad(At(-width,top,depth),At(width,top,depth),At(width,top,-depth),At(-width,top,-depth),roof);
                Door(0);
                for(int floor=0;floor<floors;floor++)
                {
                    float y=floor*3+1.12f;
                    for(int side=-1;side<=1;side+=2)
                    {
                        float x=side*2.35f,front=side*(depth+.025f),wallX=side*(width+.025f);
                        Color glazing=tower?new Color(.22f,.34f,.41f):Glass;
                        Quad(At(x-.78f,y,front),At(x+.78f,y,front),At(x+.78f,y+1.37f,front),At(x-.78f,y+1.37f,front),glazing);
                        Quad(At(-wallX,y,x-.78f),At(-wallX,y,x+.78f),
                            At(-wallX,y+1.37f,x+.78f),At(-wallX,y+1.37f,x-.78f),glazing*.80f);
                    }
                }
            }
        }

        void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Color color)
        {
            int i=vertices.Count;
            Triangle(a,b,c,color);
            color.a=1;
            vertices.Add(d);colors.Add(color);
            triangles.Add(i);triangles.Add(i+2);triangles.Add(i+3);
        }

        void Triangle(Vector3 a,Vector3 b,Vector3 c,Color color)
        {
            int i=vertices.Count;
            vertices.Add(a);vertices.Add(b);vertices.Add(c);
            color.a=1;
            colors.Add(color);colors.Add(color);colors.Add(color);
            triangles.Add(i);triangles.Add(i+1);triangles.Add(i+2);
        }

        void Reload()
        {
            Clear();
            foreach(var town in map.Towns.Towns.Values)Mark(town);
            foreach(var workplace in map.Towns.Workplaces)AddWorkplace(workplace);
        }

        void Clear()
        {
            ClearLabHouses();
            ClearRural();
            foreach(var (_,node,pad) in workplaces)
            {
                if(pad)Object.Destroy(pad);
                node.gameObject.SetActive(false);
                Object.Destroy(node.gameObject);
            }
            workplaces.Clear();
            foreach(var filter in meshes.Values)
            {
                if(filter.Filter)Object.Destroy(filter.Filter.sharedMesh);
            }
            foreach(var (_,node) in townRoots.Values)
            {
                node.gameObject.SetActive(false);
                Object.Destroy(node.gameObject);
            }
            townRoots.Clear();meshes.Clear();dirty.Clear();
            ResetOutlines();parcelLines.gameObject.SetActive(false);
        }

        public void Dispose()
        {
            map.Towns.Changed-=Mark;
            map.Towns.RuralAdded-=RuralAdded;
            map.Towns.WorkplaceAdded-=AddWorkplace;
            map.Towns.Reset-=Reload;
            map.Changed-=TerrainChanged;
            Clear();
            foreach(var mesh in industryMeshes.Values)Object.Destroy(mesh);
            Object.Destroy(root.gameObject);
            Object.Destroy(material);
            foreach(var filter in outlineChunks)Object.Destroy(filter.sharedMesh);
            Object.Destroy(parcelMaterial);
        }
    }
}

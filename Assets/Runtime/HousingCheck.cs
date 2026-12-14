#if UNITY_EDITOR || COUNTY_CAPTURE_SMOKE
using System;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public static class HousingCheck
    {
        const float Foot=.3048f;
        static readonly string[] Original={"Wrenfield","Briarwood","Fairhaven","Meadowlark","Redstone",
            "Clearwater","Highridge","Juniper","Cottonwood","Foxglove"};

        // Independent reference dimensions from the design sheets, in save ID order.
        // Each example lot is a test case, not a requirement for selection.
        static readonly (string name,int width,int depth,int frontage,int length,int stories)[] Plans={
            ("C01",24,40,40,85,1), ("C02",32,28,50,85,2), ("C03",32,44,50,100,1), ("C04",36,28,55,85,1),
            ("C05",26,32,42,80,1), ("C06",28,42,44,90,1), ("C07",30,32,45,85,2), ("C08",32,36,48,90,1),
            ("R01",50,32,65,95,1), ("R02",48,32,60,90,1), ("R03",52,42,70,105,1), ("R04",42,28,60,95,2),
            ("R05",40,34,55,95,2), ("R06",58,34,75,100,2), ("R07",60,38,80,105,2), ("R08",58,40,75,105,2),
            ("T01",32,40,50,95,2), ("T02",26,44,36,90,2), ("T03",18,46,30,90,2), ("T04",60,34,80,105,2),
            ("T05",56,36,75,105,2), ("T06",30,46,40,100,2), ("T07",40,42,55,100,2), ("T08",54,44,70,110,2),
            ("M01",14,40,30,70,1), ("M02",12,56,30,80,1), ("M03",14,56,32,85,1), ("M04",56,20,70,55,1),
            ("M05",24,40,40,75,1), ("M06",24,44,40,80,1), ("M07",26,48,42,85,1), ("M08",44,30,60,70,1)
        };

        static void Require(bool valid,string reason)
        {
            if(!valid)throw new InvalidOperationException(reason);
        }

        internal static GameObject Prefab(int id)
        {
            string name=RanchCatalog.Get(id).Name;
            var prefab=Resources.Load<GameObject>("CountyRanches/"+name+"/"+name);
            Require(prefab&&prefab.name==name,"Missing house prefab at the gameplay path for "+name);
            return prefab;
        }

        public static void Verify()
        {
            int count=RanchCatalog.Count;
            Require(count==Original.Length+Plans.Length&&Resources.LoadAll<GameObject>("CountyRanches").Length==count,
                "The full detached house catalogue must be included in the player.");
            int townTriangles=0,cityTriangles=0;
            for(int id=1;id<=count;id++)
            {
                var spec=RanchCatalog.Get(id);
                if(id<=Original.Length)
                    Require(spec.Name==Original[id-1]&&spec.Stories==1,"Changed legacy design ID "+id);
                else
                {
                    var plan=Plans[id-1-Original.Length];
                    float carport=plan.name is "M02" or "M03" or "M05"?3.2f:0;
                    Require(spec.Name==plan.name&&spec.Stories==plan.stories&&
                        Mathf.Abs(spec.Width-(plan.width*Foot+carport))<.01f&&Mathf.Abs(spec.Depth-plan.depth*Foot)<.01f,
                        plan.name+" differs from its catalogue ID, dimensions or story count.");
                }
                var prefab=Prefab(id);
                var group=prefab.GetComponent<LODGroup>();
                Require(group&&group.lodCount==3&&prefab.transform.localScale==Vector3.one,
                    spec.Name+" needs three aligned levels at metre scale.");
                var levels=group.GetLODs();
                int previous=int.MaxValue;
                Bounds total=default;
                for(int i=0;i<levels.Length;i++)
                {
                    var level=levels[i];
                    Require(level.renderers.Length==1&&level.renderers[0]&&level.screenRelativeTransitionHeight>0&&
                        (i==0||level.screenRelativeTransitionHeight<levels[i-1].screenRelativeTransitionHeight),
                        spec.Name+" needs one renderer and descending thresholds.");
                    var renderer=level.renderers[0];
                    var node=renderer.transform;
                    var mesh=renderer.GetComponent<MeshFilter>().sharedMesh;
                    Require(mesh&&node.localScale==Vector3.one&&node.localPosition==Vector3.zero&&
                        node.localRotation==Quaternion.identity&&Mathf.Abs(mesh.bounds.min.y)<.01f&&
                        mesh.bounds.size.x>spec.Width*.8f&&mesh.bounds.size.z>spec.Depth*.8f&&mesh.bounds.size.y>2,
                        $"{spec.Name} LOD{i} lost its scale, footprint or ground pivot.");
                    if(i==0)total=mesh.bounds;
                    else total.Encapsulate(mesh.bounds);
                    int triangles=0;
                    for(int part=0;part<mesh.subMeshCount;part++)triangles+=(int)mesh.GetIndexCount(part)/3;
                    Require(triangles>0&&triangles<previous&&triangles<=45093&&renderer.sharedMaterials.Length==mesh.subMeshCount&&
                        (i!=1||triangles<=400)&&(i!=2||triangles<=96),
                        $"{spec.Name} LOD{i} has invalid geometry or exceeds budget at {triangles} triangles.");
                    foreach(var mat in renderer.sharedMaterials)
                        Require(mat&&mat.shader&&mat.enableInstancing&&mat.mainTexture,spec.Name+" has an incomplete material.");
                    if(i==1)townTriangles+=triangles;
                    if(i==2)cityTriangles+=triangles;
                    previous=triangles;
                }
                Require(Mathf.Abs(total.size.x-spec.Width)<.02f&&Mathf.Abs(total.size.z-spec.Depth)<.02f&&
                    Mathf.Abs(total.center.x)<.02f&&Mathf.Abs(total.center.z-spec.CenterZ)<.02f,
                    $"{spec.Name} mesh bounds {total} disagree with the lot reservation.");
                Require(levels[1].renderers[0].sharedMaterial==levels[2].renderers[0].sharedMaterial,
                    spec.Name+" must share its atlas at town and city scale.");
            }
            Debug.Log($"Verified {count} detached prefabs. One set uses {townTriangles} town and {cityTriangles} city triangles.");
            VerifySelection();
            VerifySaves();
        }

        public static void VerifyReservation(TownHome home)
        {
            var p=home.parcel;
            var spec=RanchCatalog.Get(p.ranchId);
            Require(home.type==HousingType.House&&spec!=null&&p.stories==spec.Stories&&
                Mathf.Abs(p.buildingWidth-spec.Width)<.001f&&Mathf.Abs(p.buildingDepth-spec.Depth)<.001f&&
                p.buildingWidth+1.49f<=p.frontage,"Invalid full-size reservation for design "+p.ranchId);
            var plot=FarmPlotGeometry.Paths(p.boundary);
            void Anchor(float x,float z,float span)
            {
                for(int i=-1;i<=1;i++)
                    Require(FarmPlotGeometry.Contains(plot,TownSimulation.RuralPoint(home,x+i*span*.5f,z)),
                        spec.Name+" has an entrance outside its parcel.");
            }
            Anchor(spec.WalkX,spec.WalkZ,1.16f);
            if(spec.DriveWidth>0)Anchor(spec.DriveX,spec.DriveZ,spec.DriveWidth);
        }

        // One straight street with real parcel geometry. Place the houses on
        // opposite sides so both signs of the road tangent are exercised.
        internal static TownRecord Street(RoadNetwork.Path road)
        {
            var middle=road.At(road.Length*.5f).Point;
            var homes=new TownHome[RanchCatalog.Count];
            float travel=0;
            for(int index=0;index<homes.Length;index++)
            {
                var spec=RanchCatalog.Get(index+1);
                var plan=index<Original.Length?default:Plans[index-Original.Length];
                float frontage=index<Original.Length?28:plan.frontage*Foot;
                float depth=index<Original.Length?31:plan.length*Foot;
                int side=index<homes.Length/2?-1:1;
                if(index==0||index==homes.Length/2)travel=road.Length*.5f-250;
                var at=road.At(travel+frontage*.5f);
                float edge=road.Profile.HalfWidth+1.1f;
                FarmVertex At(float x,float z)=>new(road.At(travel+x).Offset(side*(edge+z)));
                var boundary=new FarmRing{points=new[]{At(0,0),At(frontage,0),At(frontage,depth),At(0,depth)}};
                float setback=RanchCatalog.Setback(depth);
                var center=at.Offset(side*(edge+setback+spec.Depth*.5f));
                var home=new TownHome{x=center.X,z=center.Z,heading=Mathf.Atan2(side*at.Direction.y,-side*at.Direction.x)*Mathf.Rad2Deg,
                    parcel=new TownParcel{ranchId=index+1,template="standard_detached",roadId=road.Road.id,
                        frontage=frontage,buildingWidth=spec.Width,buildingDepth=spec.Depth,stories=spec.Stories,
                        accessX=at.Point.X,accessZ=at.Point.Z,boundary=new[]{boundary}}};
                var plot=FarmPlotGeometry.Paths(home.parcel.boundary);
                Require(TownSimulation.ContainsHouse(plot,center,at.Direction,spec)&&
                    !TownSimulation.ContainsHouse(plot,at.Offset(side*edge),at.Direction,spec),
                    spec.Name+" failed oriented lot or overhang checks.");
                VerifyReservation(home);
                // Both edges of each path must stay on this lot up to the street.
                void Approach(float x,float z,float span)
                {
                    for(int i=-1;i<=1;i+=2)
                    {
                        var curb=TownSimulation.RuralPoint(home,x+i*span*.5f,spec.Depth*.5f+setback-.15f);
                        Require(FarmPlotGeometry.Contains(plot,curb)&&z<spec.Depth*.5f+setback-.15f,
                            spec.Name+" has a reversed or misplaced street approach.");
                    }
                }
                Approach(spec.WalkX,spec.WalkZ,1.16f);
                if(spec.DriveWidth>0)Approach(spec.DriveX,spec.DriveZ,spec.DriveWidth);
                homes[index]=home;
                travel+=frontage+.1f;
            }
            return new TownRecord{id=1,x=middle.X,z=middle.Z,homes=homes,roads=new[]{road.Road.id}};
        }

        static void VerifySelection()
        {
            var seen=new bool[RanchCatalog.Count+1];
            for(int i=0;i<8192;i++)
            {
                float frontage=5+i%23,depth=15+i%26;
                int id=RanchCatalog.Select(i*2.17,i*3.43,frontage,depth);
                if(id==0)continue;
                var spec=RanchCatalog.Get(id);
                Require(spec.Width+1.5f<=frontage&&spec.Depth+RanchCatalog.Setback(depth)<=depth+.001f,
                    spec.Name+" was selected for a plot that is too small.");
                seen[id]=true;
            }
            for(int id=1;id<seen.Length;id++)
                Require(seen[id],RanchCatalog.Get(id).Name+" is unreachable in the residential lot sample.");
        }

        static void VerifySaves()
        {
            var map=new TerrainMap(manualRoadsOnly:true);
            var center=map.Jurisdictions.Find("kingsford").Label;
            MapPoint End(int sign)=>new(center.X+sign*525,center.Z+sign*280);
            map.BeginStroke();map.Dab(center,900,1,1.5f,BrushMode.Flatten,160);map.EndStroke();
            using var session=new TerrainSession(map);
            Require(session.BuildRoad(RoadRequest.Between(End(-1),End(1),null,type:RoadType.LocalStreet)),
                "Could not place the housing test road.");
            var street=Street(map.Roads.Roads[1]);
            map.Towns.Receive(street);
            var save=TerrainMap.ParseSave(map.CreateSave(null,new GameState{
                speed=0,focusX=center.X,focusZ=center.Z,range=340,pitch=65}));
            session.LoadSave(save);
            var restored=map.Towns.Towns[1].Homes;
            Require(restored.Count==street.homes.Length,"Save lost a detached home.");
            for(int i=0;i<restored.Count;i++)
            {
                Require(restored[i].parcel.ranchId==i+1,"Save reassigned design "+(i+1));
                VerifyReservation(restored[i]);
            }
            street.homes[^1].parcel.buildingWidth*=.8f;
            Require(!TownSimulation.Valid(street),"A scaled house passed save validation.");
            Debug.Log($"Housing round trip passed. All {restored.Count} full-size designs retained their properties and approaches.");
        }
    }
}
#endif

using System.Collections.Generic;
using UnityEngine;
using Object=UnityEngine.Object;

namespace ProjectCounty.Foundation
{
    public sealed partial class TownView
    {
        readonly GameObject[] ranchPrefabs=new GameObject[RanchCatalog.Count];
        readonly Dictionary<long,float> gradeSamples=new();
        static readonly Color Concrete=new(.58f,.54f,.48f);

        // Parent instances to the same town as their yard so a floating-origin
        // change moves both together. One shared prefab per design owns all LODs.
        RanchSpec SeatRanch(TownHome home,Transform parent,BuildingChunk chunk,int slot,
            Quaternion turn,ref Vector3 location)
        {
            int id=home.type==HousingType.House&&home.parcel?.boundary is {Length:>0}
                ?home.parcel.ranchId:0;
            var spec=RanchCatalog.Get(id);
            ref var old=ref chunk.Ranches[slot];
            if(old.node&&old.design!=spec)chunk.RemoveRanch(slot);
            if(spec==null)return null;
            if(!old.node)
            {
                ref var prefab=ref ranchPrefabs[id-1];
                if(!prefab)prefab=Resources.Load<GameObject>("CountyRanches/"+spec.Name+"/"+spec.Name);
                if(!prefab)return null;
                old=(spec,Object.Instantiate(prefab,parent,false).transform);
            }

            // The real house stays level. Sample the footprint once per rebuild,
            // then support the exposed wall edges below the highest point.
            gradeSamples.Clear();
            float Ground(float x,float z)
            {
                var offset=turn*new Vector3(x,0,z);
                return map.Height(new MapPoint(home.x+offset.x,home.z+offset.z),gradeSamples);
            }
            float grade=float.NegativeInfinity;
            for(int z=-1;z<=1;z++)
            for(int x=-1;x<=1;x++)
                grade=Mathf.Max(grade,Ground(x*spec.Width*.5f,z*spec.Depth*.5f));
            foreach(var p in spec.Walls)grade=Mathf.Max(grade,Ground(p.x,p.y));
            location.y=grade+.06f;
            old.node.localRotation=turn;
            old.node.localPosition=location-turn*new Vector3(0,0,spec.CenterZ);

            int last=spec.Walls.Length-1;
            for(int i=0;i<spec.Walls.Length;last=i++)
            {
                var a=spec.Walls[last];var b=spec.Walls[i];
                var u=location+turn*new Vector3(a.x,0,a.y);
                var v=location+turn*new Vector3(b.x,0,b.y);
                float bottom=Mathf.Min(Ground(a.x,a.y),Ground(b.x,b.y))-.45f;
                Quad(new Vector3(u.x,bottom,u.z),new Vector3(v.x,bottom,v.z),v,u,Concrete);
            }
            return spec;
        }
    }
}

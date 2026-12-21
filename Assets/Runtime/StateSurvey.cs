using System;
using System.Collections.Generic;

namespace ProjectCounty.Foundation
{
    // The nation is the entire map. State geometry is immutable even when live
    // towns change their outlines or a different number of counties is requested.
    public sealed class StateSurvey
    {
        static readonly string[] Names={
            "Asteria","Westhaven","Montara","Lakemont","Ridgeland","Columbia",
            "Ashland","New Albion","Northmere","Grand Mesa","Caledonia","Evergreen",
            "Marquette","Franklin","Highland","Arcadia","Keystone","Eastland",
            "Allegheny","Cascadia","Clearwater","Prairie","Deseret","Cherokee"
        };

        public sealed class State
        {
            public readonly int Index,CountyCount;
            public readonly string Id,Name;
            public readonly MapPoint Label;
            public readonly IReadOnlyList<MapPoint> Perimeter;
            public readonly double LandSquareMiles,WaterSquareMiles;
            readonly double west,east,south,north;

            internal State(int seed,string name,int index,int counties,MapPoint label,MapPoint[] ring,double land,double water)
            {
                Index=index;
                Id="state-"+index;
                Name=name??Names[(seed+index*7)%Names.Length];
                CountyCount=counties;
                Label=label;
                Perimeter=Array.AsReadOnly(ring);
                LandSquareMiles=land;
                WaterSquareMiles=water;
                west=east=label.X;
                south=north=label.Z;
                foreach(var p in ring)
                {
                    west=Math.Min(west,p.X);east=Math.Max(east,p.X);
                    south=Math.Min(south,p.Z);north=Math.Max(north,p.Z);
                }
            }

            public bool Contains(MapPoint point,bool includeEdge=true)=>
                point.X>=west&&point.X<=east&&point.Z>=south&&point.Z<=north&&
                JurisdictionMap.Area.Contains(Perimeter,point,includeEdge);
        }

        public readonly IReadOnlyList<State> Areas;
        // Zero-based arcs from the same signed border table used by the counties.
        public readonly IReadOnlyList<int> BorderIds;
        public readonly double LandSquareMiles,WaterSquareMiles;
        readonly State[] byCountyIndex;
        readonly Dictionary<string,State> byCountyId=new(StringComparer.Ordinal);

        // Count divisions that needed a second route before both sides were viable.
        public readonly int AdjustedSplits;

        internal StateSurvey(State[] states,JurisdictionMap catalog,int counties,int adjustedSplits)
        {
            AdjustedSplits=adjustedSplits;
            Areas=Array.AsReadOnly(states);
            byCountyIndex=new State[counties];
            int index=0;
            foreach(var state in states)
            {
                LandSquareMiles+=state.LandSquareMiles;
                WaterSquareMiles+=state.WaterSquareMiles;
                for(int i=0;i<state.CountyCount;i++,index++)
                    byCountyIndex[index]=state;
            }

            // A state boundary is a shared county arc with different parents.
            // Exclude the outer rim and city polygons from this layer.
            var owners=new Dictionary<int,State>();
            var edges=new List<int>();
            // The public catalog sorts IDs lexically (county-10 precedes county-2).
            // Ownership follows the numeric survey indices, never that display order.
            for(int id=0;id<counties;id++)
            {
                var county=catalog.Find("county-"+id);
                var state=byCountyIndex[id];
                byCountyId.Add(county.Id,state);
                foreach(int signed in county.Ring)
                {
                    int edge=Math.Abs(signed)-1;
                    if(!owners.TryGetValue(edge,out var other))owners.Add(edge,state);
                    else if(state!=other)edges.Add(edge);
                }
            }
            BorderIds=edges.AsReadOnly();
        }

        // Shared edges belong to the first state in survey order. Counties
        // are published in the same order, so a boundary pick stays consistent.
        public State StateAt(MapPoint point)
        {
            foreach(var state in Areas)if(state.Contains(point))return state;
            return null;
        }

        internal State Owner(int countyIndex)=>byCountyIndex[countyIndex];

        public State StateFor(JurisdictionMap.Area area)
        {
            if(area==null)return null;
            // A town founded after the original survey may have no assigned county.
            if(area.IsCity&&area.CountyId==null)return StateAt(area.Label);
            return byCountyId.TryGetValue(area.IsCity?area.CountyId:area.Id,out var state)?state:null;
        }
    }
}

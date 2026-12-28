using System;
using System.Collections.Generic;
using Clipper2Lib;
using UnityEngine;
using Land=ProjectCounty.Foundation.FarmPlotGeometry;

namespace ProjectCounty.Foundation
{
    // The authoritative plan travels with the city. Only the host runs the
    // planners. Progress is measured in simulation reviews, never render frames.
    public enum SubdivisionStage { Planned, Approved, Building, Open, Filled, Deferred }
    public enum CorridorStage { Direction, Planned, Reserved, Established }

    [Serializable] public sealed class CityCorridor
    {
        public PlannedStreet line;
        public CorridorStage stage;
        public int district;
        public double cost;
        public string purpose;
    }

    [Serializable] public sealed class NeighborhoodPlan
    {
        public int id,formed,designed,homes,households,jobs,forecast,available,committed,pressure;
        public int nextSurvey,turn,stalls,ruralHomes,redirectedIn,redirectedOut;
        public double acres,targetAcres;
        public float phase;
        public float minimumLot,maximumLot,lotAcres,depthRatio,pendingLot;
        public int phaseSamples,standardReview,pendingSince;
        public FarmVertex focus;
        public FarmRing[] boundary;
        public string origin,status;
        public PlannedStreet[] streets=Array.Empty<PlannedStreet>();

        [NonSerialized] Paths64 shape;
        internal Paths64 Shape=>shape??=Land.Paths(boundary);
        [NonSerialized] FarmBounds? bounds;
        internal FarmBounds Bounds=>bounds??=Land.Bounds(Shape);
        internal bool Contains(MapPoint p)=>Bounds.Contains(p)&&Land.Contains(Shape,p);
        internal NeighborhoodPlan Copy()=>(NeighborhoodPlan)MemberwiseClone();
    }

    // Lot numbers survive road renumbering at construction, save/load,
    // redevelopment, and gaps left by a later player edit.
    [Serializable] public sealed class SurveyedLot
    {
        public int leg,side;
        public float travel,depthRatio;
        public double acres;
        public bool occupied;
        public string exception,unavailable;
        public TownHome site;
        [NonSerialized] Paths64 shape;
        internal Paths64 Shape=>shape??=Land.Paths(site.parcel.boundary);
        internal SurveyedLot With(TownHome home,bool sold)
        {
            var lot=(SurveyedLot)MemberwiseClone();
            if(home.parcel.boundary!=site.parcel.boundary)
            {
                lot.shape=Land.Paths(home.parcel.boundary);
                lot.acres=Land.Acres(lot.shape);
            }
            lot.site=home;lot.occupied=sold;
            return lot;
        }
    }

    [Serializable] public sealed class SubdivisionPlan
    {
        public int id,district,created,changed,opened,capacity,occupied,blocked;
        internal int Vacant=>capacity-occupied-blocked;
        public double acres;
        public float lotAcres,minimumLot,maximumLot;
        public SurveyedLot[] lots;
        public SubdivisionStage stage;
        public FarmRing[] boundary;
        public PlannedStreet[] streets;
        public string reason;
        [NonSerialized] Paths64 shape;
        // Multiple rows on opposite sides of a road are separate islands.
        // Preserve the winding of every ring, including interior holes.
        internal Paths64 Shape=>shape??=Land.OrientedPaths(boundary);
        [NonSerialized] FarmBounds? bounds;
        internal FarmBounds Bounds=>bounds??=Land.Bounds(Shape);
        internal bool Contains(MapPoint p)=>Bounds.Contains(p)&&Land.Contains(Shape,p);
        internal void SetLots(SurveyedLot[] surveyed)
        {
            lots=surveyed;capacity=lots.Length;occupied=blocked=0;acres=0;
            var titles=new Paths64();
            foreach(var lot in surveyed)
            {
                if(lot.occupied)occupied++;
                if(!string.IsNullOrEmpty(lot.unavailable))blocked++;
                acres+=lot.acres;
                titles.AddRange(lot.Shape);
            }
            shape=Clipper.Union(titles,FillRule.NonZero);
            boundary=Land.Rings(shape);
            bounds=null;
        }
        internal bool Committed=>stage==SubdivisionStage.Approved||stage==SubdivisionStage.Building;
        internal bool Built=>stage==SubdivisionStage.Open||stage==SubdivisionStage.Filled;
        internal bool Aged(int review)=>review-opened>Math.Max(32,capacity*3);
        [NonSerialized] Paths64 pavement;
        internal Paths64 Pavement
        {
            get
            {
                if(pavement!=null)return pavement;
                pavement=new Paths64();
                foreach(var l in streets)
                    pavement.AddRange(Land.Road(new RoadNetwork.Path(new RoadRecord{
                        x0=l.x0,z0=l.z0,x1=l.x1,z1=l.z1,bendX=l.bendX,bendZ=l.bendZ,
                        type=l.type,curved=l.curved,turnaround=l.turnaround})));
                return pavement;
            }
        }
        internal SubdivisionPlan Copy()=>(SubdivisionPlan)MemberwiseClone();
    }

    [Serializable] public sealed class CityDevelopment
    {
        public bool roadsFirst;
        public int revision,review,nextDesign,nextArterial,nextSurvey,municipalVersion,employment,splitReview;
        public int employmentLayout,designedRoads;
        public double municipalAcres;
        public int nextDistrict=1,nextSubdivision=1,baselineReview,baselineHouseholds,forecast,marketDemand;
        public int available,committed,remaining,permits,opened,newStreets,majorBuilt,lastRoad,lastHome;
        public int attempts,rejected,volume,lastArterial;
        public int retiredByEdit,accessBuilt,lastAccess;
        public int surveyedLots,retiredLots,relocations,rejectedLayouts,nextGroundCheck;
        public int[] openedRoads=Array.Empty<int>();
        public int sideSurveys,blockCandidates,blockFits,blocksPlanned;
        public PlannedStreet[] approaches=Array.Empty<PlannedStreet>();
        public string arterialDecision,designReason;
        public List<NeighborhoodPlan> districts=new();
        public List<SubdivisionPlan> subdivisions=new();
        public List<CityCorridor> corridors=new();
        public int[] promoted=Array.Empty<int>();

        // Do not expose a half-updated layout to the renderer, network or saves.
        // Boundaries and arrays of streets are immutable once published.
        internal CityDevelopment Draft()
        {
            var d=(CityDevelopment)MemberwiseClone();
            d.districts=districts.ConvertAll(p=>p.Copy());
            d.subdivisions=subdivisions.ConvertAll(p=>p.Copy());
            d.corridors=new List<CityCorridor>(corridors);
            return d;
        }
    }

    public sealed partial class TownSimulation
    {
        public sealed partial class Town
        {
            public CityDevelopment Development {get;internal set;}
            internal bool Redesign;
            internal bool InConstruction(MapPoint p)
            {
                foreach(var sub in Development.subdivisions)
                    if(sub.Committed&&sub.Contains(p))return true;
                return false;
            }
        }

        internal event Action<Town,int[]> DevelopmentChanged;

        // Removing unused pavement is a player edit on both the host and
        // guests. Keep the remaining legs and their properties. The old
        // subdivision can no longer supply all of its surveyed frontage.
        void ForgetStreet(Town t,RoadNetwork.Path path)
        {
            int id=path.Road.id;
            t.Frontage.Streets.Remove(path);
            var plan=t.Development;
            bool owned=t.roads.Contains(id);
            if(!owned&&!plan.corridors.Exists(c=>c.line.builtId==id))return;
            if(owned)
            {
                // Every city retains a founding connection for job routing.
                if(t.roads.Count==1)
                    foreach(var h in t.homes)
                        if(h.parcel!=null&&map.Roads.Roads.ContainsKey(h.parcel.roadId))
                        {t.roads.Add(h.parcel.roadId);break;}
                if(t.roads.Count>1)t.roads.Remove(id);
            }
            var next=plan.Draft();
            next.corridors.RemoveAll(c=>c.line.builtId==id);
            next.promoted=Array.FindAll(next.promoted,n=>n!=id);
            next.openedRoads=Array.FindAll(next.openedRoads,n=>n!=id);
            for(int i=next.subdivisions.Count-1;i>=0;i--)
            {
                var s=next.subdivisions[i];
                if(!s.Built||!Array.Exists(s.streets,l=>l.builtId==id))continue;
                RetireLeg(next,s,id);
            }
            next.nextDesign=next.nextSurvey=0;
            t.Redesign=t.PlanDirty=true;
            t.RecordChanges(next);
            t.Development=next;
        }

        // Explicit limits here are serialization safety bounds, not city growth
        // quotas. Map-derived outlines can contain islands of excluded terrain.
        internal static bool ValidDevelopment(CityDevelopment plan,double extent,HashSet<int> owned=null)
        {
            if(plan==null)return true;
            if(plan.revision<0||plan.review<0||plan.nextDistrict<1||plan.nextSubdivision<1||
                plan.districts==null||plan.subdivisions==null||plan.corridors==null||plan.promoted==null||plan.openedRoads==null||
                plan.designedRoads<0||plan.retiredByEdit<0||plan.accessBuilt<0||plan.lastAccess<0||plan.lastAccess>plan.review||
                !double.IsFinite(plan.municipalAcres)||plan.municipalAcres<0||
                !Lines(plan.approaches,false)||Array.Exists(plan.approaches,p=>p.type!=RoadType.Arterial||p.curved||
                    Math.Abs(p.width-ReservedWidth(RoadType.Arterial))>.001f)||
                plan.districts.Count>65536||plan.subdivisions.Count>262144||plan.corridors.Count>131072||
                plan.arterialDecision?.Length>160||plan.designReason?.Length>160)return false;
            var districts=new HashSet<int>();
            var projects=new HashSet<int>();
            var segments=new HashSet<int>();
            foreach(var d in plan.districts)
                if(d==null||d.id<1||d.id>=plan.nextDistrict||!districts.Add(d.id)||!ValidPoint(d.focus.Point,extent)||
                    !double.IsFinite(d.acres)||d.acres<=0||!double.IsFinite(d.targetAcres)||d.targetAcres<=0||
                    !float.IsFinite(d.phase)||d.phase<0||d.phase>1||d.status?.Length>160||d.origin?.Length>100||
                    !ValidBand(d.minimumLot,d.lotAcres,d.maximumLot)||!(d.depthRatio>=1&&d.depthRatio<=1.75f)||
                    !Outline(d.boundary)||!DistrictLines(d.streets))return false;
            foreach(var s in plan.subdivisions)
            {
                if(s==null||s.id<1||s.id>=plan.nextSubdivision||!projects.Add(s.id)||!districts.Contains(s.district)||
                    !double.IsFinite(s.acres)||s.acres<=0||s.capacity<1||s.occupied<0||s.reason?.Length>160||
                    s.created<1||s.changed<s.created||s.changed>plan.review||
                    (s.Built?s.opened<s.created||s.opened>s.changed:s.opened!=0)||
                    (uint)s.stage>(uint)SubdivisionStage.Deferred||!Outline(s.boundary)||
                    s.streets==null||s.streets.Length is <1 or >5||!s.Built&&s.streets.Length%2==0||!Lines(s.streets,s.Built)||
                    !ValidBand(s.minimumLot,s.lotAcres,s.maximumLot)||!ValidSurvey(s,extent))return false;
                if(s.Built)foreach(var line in s.streets)
                    if(!segments.Add(line.builtId)||owned!=null&&!owned.Contains(line.builtId))return false;
            }
            foreach(var c in plan.corridors)
                if(c==null||c.purpose?.Length>120||!double.IsFinite(c.cost)||(uint)c.stage>(uint)CorridorStage.Established||
                    !Line(c.line,c.stage==CorridorStage.Established)||!Major(c.line.type))return false;
            if(!Owned(plan.promoted)||!Owned(plan.openedRoads))return false;
            return true;

            static bool ValidBand(float low,float target,float high)=>
                low>=.19f&&target>=low&&target<=high&&high<=12.01f;

            bool Owned(int[] values)
            {
                var ids=new HashSet<int>();
                foreach(int id in values)
                    if(id<=0||!ids.Add(id)||owned!=null&&!owned.Contains(id))return false;
                return true;
            }

            bool Outline(FarmRing[] rings)
            {
                if(rings==null||rings.Length==0||rings.Length>4096)return false;
                foreach(var r in rings)
                {
                    if(r?.points==null||r.points.Length<3||r.points.Length>32768)return false;
                    foreach(var v in r.points)if(!ValidPoint(v.Point,extent))return false;
                }
                return true;
            }
            bool DistrictLines(PlannedStreet[] lines)
            {
                if(lines==null||lines.Length>65536)return false;
                foreach(var line in lines)
                    if(line==null||line.builtId<0||!Line(line,line.builtId>0))return false;
                return true;
            }
            bool Lines(PlannedStreet[] lines,bool built)
            {
                if(lines==null||lines.Length>65536)return false;
                foreach(var line in lines)if(!Line(line,built))return false;
                return true;
            }
            bool Line(PlannedStreet line,bool built)=>line!=null&&line.reason?.Length<=128&&
                ValidPoint(line.Start,extent)&&ValidPoint(line.End,extent)&&DistanceSquared(line.Start,line.End)>1&&
                (!line.curved||ValidPoint(line.Control,extent))&&float.IsFinite(line.width)&&line.width>=0&&line.width<=100&&
                (line.type==RoadType.LocalStreet||Major(line.type))&&(built?line.builtId>0:line.builtId==0);
        }

        internal void ReceiveDevelopment(int id,CityDevelopment design,int[] built)
        {
            if(!towns.TryGetValue(id,out var town)||design==null||design.revision<=town.Development.revision||built==null)
                throw new ArgumentException("Invalid neighborhood update.");
            var ids=new HashSet<int>(town.roads);
            foreach(int road in built)
                if(!map.Roads.Roads.ContainsKey(road)||!ids.Add(road))throw new ArgumentException("Unknown subdivision street.");
            if(!ValidDevelopment(design,map.ExtentMetres,ids))throw new ArgumentException("Invalid neighborhood plan.");
            town.roads.AddRange(built);
            if(built.Length>0)Served(town);
            ApplyDevelopment(town,design);
            RefreshReservations(town);
        }

        static void Served(Town town)
        {
            town.policy.awaitingDevelopment=false;
            town.policy.access=null;
            town.policy.pressure=0;
            town.PlanDirty=true;
        }

        void ApplyDevelopment(Town town,CityDevelopment design)
        {
            town.RecordChanges(design);
            town.Development=design;
            foreach(int id in design.promoted)
                if(map.Roads.Roads.TryGetValue(id,out var road)&&road.Road.type==RoadType.LocalStreet)
                    road.CollectorRoute=true;
        }

        static PlannedStreet LineBetween(MapPoint a,MapPoint b,RoadType type,string reason,int id=0)=>
            new(){x0=a.X,z0=a.Z,x1=b.X,z1=b.Z,type=type,width=Major(type)?ReservedWidth(type):0,
                reason=reason,builtId=id};
        internal static float ReservedWidth(RoadType role)=>2*(role==RoadType.Arterial?
            RoadProfile.ArterialSetback:RoadProfile.For(role).HalfWidth);
        static MapPoint Middle(MapPoint a,MapPoint b)=>new((a.X+b.X)*.5,(a.Z+b.Z)*.5);
        static NeighborhoodPlan DistrictAt(CityDevelopment city,MapPoint p,bool nearest=false)
        {
            NeighborhoodPlan result=null;
            double distance=double.MaxValue;
            foreach(var d in city.districts)
            {
                if(d.Contains(p))return d;
                if(!nearest)continue;
                double test=DistanceSquared(d.focus.Point,p);
                if(test<distance){distance=test;result=d;}
            }
            return result;
        }
    }
}

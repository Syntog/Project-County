using System;
using System.Collections.Generic;
using Clipper2Lib;
using UnityEngine;
using Land=ProjectCounty.Foundation.FarmPlotGeometry;
using Street=ProjectCounty.Foundation.RoadNetwork.Path;

namespace ProjectCounty.Foundation
{
    public sealed partial class TownSimulation
    {
        // The acreage bands double from the downtown to the rural fringe.
        // Population only tightens a geographic target, never creates demand.
        static double NeighborhoodAcres(float phase,int households,double acres)
        {
            double baseSize=40*Math.Pow(2,5*Math.Clamp(phase,0,1));
            double density=households/Math.Max(1,acres);
            return Math.Max(40,baseSize/Math.Clamp(1+.18*density,1,1.6));
        }

        static Vector2 LeftOf(Vector2 a)=>new(-a.y,a.x);
        static float Along(MapPoint origin,MapPoint p,Vector2 axis)=>
            (float)((p.X-origin.X)*axis.x+(p.Z-origin.Z)*axis.y);
        static MapPoint WorldPoint(Point64 v)=>new(v.X/Land.Units,v.Y/Land.Units);

        static (float min,float max) SpanAlong(Paths64 shape,MapPoint origin,Vector2 axis)
        {
            float min=float.PositiveInfinity,max=float.NegativeInfinity;
            foreach(var ring in shape)
            foreach(var vertex in ring)
            {
                float u=Along(origin,WorldPoint(vertex),axis);
                min=Math.Min(min,u);max=Math.Max(max,u);
            }
            return (min,max);
        }

        static Street LocalAxis(List<Street> streets,MapPoint focus)
        {
            Street best=null;
            double score=double.PositiveInfinity;
            foreach(var s in streets)
            {
                if(!HasFrontage(s)||s.Length<50)continue;
                double cost=Math.Sqrt(DistanceSquared(s.Nearest(focus).Point,focus))-
                    (Major(Role(s))?100:0)-Math.Min(45,s.Length*.1);
                if(cost>=score)continue;
                best=s;score=cost;
            }
            return best;
        }

        // Seed planning areas on real land. Through routes and water divide
        // the city before acreage comes into play. The coarse terrain mask is
        // for planning only. Street permits always survey full resolution.
        IEnumerable<byte> PartitionCity(GrowthReview work,CityDevelopment city,List<Street> access,
            Func<MapPoint,bool> wet)
        {
            var t=work.Town;
            var land=MunicipalShape(t.Limits);
            var bounds=Land.Bounds(land);
            var barriers=new Paths64();
            RiverBanks(bounds,barriers);
            int across=Math.Clamp((int)Math.Ceiling(bounds.Width/44),4,100);
            int high=Math.Clamp((int)Math.Ceiling(bounds.Height/44),4,100);
            double dx=bounds.Width/across,dz=bounds.Height/high;
            for(int j=0;j<high;j++)
            {
                double z=bounds.Bottom+j*dz;
                int begin=-1;
                for(int i=0;i<=across;i++)
                {
                    double x=bounds.Left+i*dx;
                    var p=new MapPoint(x+dx*.5,z+dz*.5);
                    bool barrier=i<across&&t.Limits.Contains(p)&&(!Dry(p,wet)||NaturalWater(p)||
                        Math.Abs(map.GroundHeight(new MapPoint(x,z))-map.GroundHeight(p))>.28*(dx+dz));
                    if(barrier&&begin<0)begin=i;
                    if(!barrier&&begin>=0)
                    {
                        barriers.AddRange(Land.Box(new FarmBounds(bounds.Left+begin*dx,z,x,z+dz)));
                        begin=-1;
                    }
                }
                yield return 0;
            }
            foreach(var path in access)
            {
                if(Role(path) is not (RoadType.Arterial or RoadType.Interstate or RoadType.DividedHighway or RoadType.RegionalHighway))
                    continue;
                if(path.Length<140||path.Road.structure==RoadStructure.Tunnel)continue;
                barriers.AddRange(Land.Road(path));
                yield return 0;
            }
            var pieces=Land.Parts(ClipType.Difference,land,barriers);
            var previous=city.districts;
            // Reuse the existing partition. Starting again at the new city
            // centroid on annexation can collapse several mature areas into
            // one when a former dividing line now crosses a subdivision.
            if(previous.Count>0)
            {
                var dry=new Paths64();
                foreach(var p in pieces)dry.AddRange(p);
                var known=new Paths64();
                pieces.Clear();
                foreach(var old in previous)
                {
                    known.AddRange(old.Shape);
                    pieces.AddRange(Land.Parts(ClipType.Intersection,old.Shape,dry));
                    yield return 0;
                }
                foreach(var addition in Land.Parts(ClipType.Difference,dry,known))
                {
                    yield return 0;
                    double acres=Land.Acres(addition);
                    if(acres<.1)continue;
                    // Small annexations are extensions of the closest area
                    // sharing an edge. Large ones can form a new market.
                    var focus=Land.Interior(addition);
                    if(acres<Math.Max(30,NeighborhoodAcres(t.Limits.SettlementPhase(focus),0,acres)*.32))
                    {
                        int join=-1;
                        double closest=double.PositiveInfinity;
                        Paths64 united=null;
                        var box=Land.Bounds(addition).Expanded(.2f);
                        for(int n=0;n<pieces.Count;n++)
                        {
                            var other=pieces[n];
                            var boundsOfOther=Land.Bounds(other);
                            if(!box.Overlaps(boundsOfOther))continue;
                            double distance=DistanceSquared(focus,boundsOfOther.Center);
                            if(distance>=closest)continue;
                            var parts=Land.Parts(ClipType.Union,other,addition);
                            if(parts.Count!=1)continue;
                            join=n;closest=distance;united=parts[0];
                        }
                        if(join>=0){pieces[join]=united;continue;}
                    }
                    pieces.Add(addition);
                }
            }
            var pending=new Queue<Paths64>(pieces);
            var fresh=new List<NeighborhoodPlan>();
            var used=new HashSet<int>();
            while(pending.Count>0)
            {
                yield return 0;
                var piece=pending.Dequeue();
                double acres=Land.Acres(piece);
                if(acres<3||!Land.HasWorkingWidth(piece,10))continue;
                var box=Land.Bounds(piece);
                var point=Land.Interior(piece);
                int people=0;
                foreach(var h in t.homes)
                    if(box.Contains(h.Point)&&Land.Contains(piece,h.Point))people+=Town.Units(h.type);
                float phase=Mathf.Clamp01(t.Limits.SettlementPhase(point));
                var target=NeighborhoodAcres(phase,people,acres);
                var band=SurveyBand(t,piece,access,wet);
                yield return 0;
                if((acres>target*1.16||band.Mixed)&&acres>=80&&TryDivide(piece,box,point,acres))
                    continue;
                NeighborhoodPlan inherited=null;
                foreach(var old in previous)
                    if(!used.Contains(old.id)&&Land.Contains(piece,old.focus.Point))
                    {inherited=old;break;}
                var d=new NeighborhoodPlan{id=inherited?.id??city.nextDistrict++,formed=inherited?.formed??city.review,
                    boundary=Land.Rings(piece),acres=acres,targetAcres=target,phase=phase,focus=new FarmVertex(point),
                    origin=inherited?.origin??(Land.Contains(piece,t.Center)?"Founding area":"Expansion"),
                    status="Potential",nextSurvey=city.review,turn=inherited?.turn??0};
                if(inherited!=null)
                {
                    d.streets=inherited.streets;
                    d.lotAcres=inherited.lotAcres;d.depthRatio=inherited.depthRatio;
                    d.minimumLot=inherited.minimumLot;d.maximumLot=inherited.maximumLot;
                    d.standardReview=inherited.standardReview;d.pendingLot=inherited.pendingLot;
                    d.pendingSince=inherited.pendingSince;
                    d.jobs=inherited.jobs;d.forecast=inherited.forecast;d.available=inherited.available;
                    if(Math.Abs(inherited.acres-acres)<.05&&Math.Abs(inherited.phase-phase)<.09)
                    {
                        d.designed=inherited.designed;
                        d.focus=inherited.focus;
                        d.boundary=inherited.boundary;
                        d.nextSurvey=inherited.nextSurvey;
                        d.stalls=inherited.stalls;
                    }
                }
                if(inherited==null||city.employmentLayout!=t.Development.employmentLayout)
                {
                    d.jobs=0;
                    foreach(var job in t.Employers)if(d.Contains(job.Point))d.jobs+=job.Households;
                }
                SelectLotStandard(t,city,d,band);
                fresh.Add(d);
                used.Add(d.id);
            }
            // A temporarily flooded settlement keeps its earlier plan.
            if(fresh.Count==0)yield break;
            city.districts=fresh;
            city.splitReview=city.review;
            foreach(var s in city.subdivisions)
            {
                // A split can leave the old focus on the opposite side of a
                // real barrier. Keep the survey intact under the district
                // containing the largest number of its actual house sites.
                int best=0,owner=s.district;
                foreach(var candidate in fresh)
                {
                    if(!candidate.Bounds.Overlaps(s.Bounds))continue;
                    int count=0;
                    foreach(var lot in s.lots)if(candidate.Contains(lot.site.Point))count++;
                    if(count>best||count==best&&candidate.id==s.district){best=count;owner=candidate.id;}
                }
                s.district=used.Contains(owner)?owner:DistrictAt(city,s.lots[0].site.Point,true).id;
            }

            bool TryDivide(Paths64 piece,FarmBounds box,MapPoint point,double acres)
            {
                var street=LocalAxis(access,point);
                var axis=street?.Nearest(point).Direction??Vector2.right;
                var cross=LeftOf(axis);
                var x=SpanAlong(piece,box.Center,axis);
                var z=SpanAlong(piece,box.Center,cross);
                if(z.max-z.min>x.max-x.min){axis=cross;cross=LeftOf(axis);x=z;}
                float span=x.max-x.min;
                // Prefer a nearby public alignment. A division only changes
                // responsibility. All built roads and property titles survive.
                float offset=0;
                float best=span*.14f;
                foreach(var s in access)
                {
                    if(s.Length<90)continue;
                    var at=s.Nearest(box.Center);
                    float u=Along(box.Center,at.Point,axis);
                    if(Math.Abs(u)>=best||Math.Abs(Vector2.Dot(at.Direction,cross))<.95f)continue;
                    best=Math.Abs(u);offset=u;
                }
                float r=(float)(box.Width+box.Height+100);
                foreach(float delta in new[]{offset,-.12f*span,.12f*span,-.21f*span,.21f*span})
                {
                    var center=Move(box.Center,axis,delta);
                    var a=Move(center,cross,-r);var b=Move(center,cross,r);
                    var mask=new Paths64{Land.Path(new[]{new FarmVertex(a),new FarmVertex(b),
                        new FarmVertex(Move(b,axis,r*2)),new FarmVertex(Move(a,axis,r*2))})};
                    bool cuts=false;
                    foreach(var s in city.subdivisions)
                    {
                        if(!s.Built&&!s.Committed||!box.Overlaps(Land.Bounds(s.Shape)))continue;
                        var range=SpanAlong(s.Shape,center,axis);
                        if(range.min< -8&&range.max>8){cuts=true;break;}
                    }
                    if(cuts)continue;
                    var left=Land.Parts(ClipType.Intersection,piece,mask);
                    var right=Land.Parts(ClipType.Difference,piece,mask);
                    if(left.Count==0||right.Count==0||Land.Acres(left[0])<acres*.23||Land.Acres(right[0])<acres*.23)continue;
                    foreach(var part in left)pending.Enqueue(part);
                    foreach(var part in right)pending.Enqueue(part);
                    return true;
                }
                return false;
            }
        }

        // Intersect each design axis with the actual polygon, preserving holes
        // and separate spans on opposite sides of a bend in the shoreline.
        static IEnumerable<(MapPoint start,MapPoint end)> CutLine(Paths64 shape,MapPoint point,Vector2 along)
        {
            var side=LeftOf(along);
            var cuts=new List<float>();
            foreach(var ring in shape)
            {
                var last=WorldPoint(ring[^1]);
                float v=Along(point,last,side);
                foreach(var vertex in ring)
                {
                    var next=WorldPoint(vertex);
                    float w=Along(point,next,side);
                    if((v<0)!=(w<0))
                        cuts.Add(Mathf.Lerp(Along(point,last,along),Along(point,next,along),v/(v-w)));
                    v=w;last=next;
                }
            }
            cuts.Sort();
            for(int i=0;i+1<cuts.Count;i+=2)
                if(cuts[i+1]-cuts[i]>42)
                    yield return (Move(point,along,cuts[i]),Move(point,along,cuts[i+1]));
        }

        // Draw a master street pattern across the district. Long continuous
        // routes are collectors. Side streets vary by local phase, lot depth
        // and topography. At permit time only the connected piece is surveyed.
        IEnumerable<byte> DesignNeighborhood(Town t,NeighborhoodPlan d,List<Street> access,CityDevelopment city)
        {
            var focus=d.focus.Point;
            var basis=LocalAxis(access,focus);
            if(basis==null)yield break;
            var at=basis.Nearest(focus);
            var along=at.Direction;
            var cross=LeftOf(along);
            var output=new List<PlannedStreet>();
            var shape=d.Shape;
            var box=Land.Bounds(shape);
            // Retain through streets unless the ground or network has
            // actually changed under them. Only redraw uncommitted locals.
            foreach(var line in d.streets)
            {
                if(line.type!=RoadType.Collector)continue;
                var mid=Middle(line.Start,line.End);
                if(!d.Contains(mid)||!t.Limits.ContainsSegment(line.Start,line.End)||
                    CrossesBank(line.Start,line.End,line.width)||!ReservationFree(line.Start,line.End,line.width))continue;
                if(access.Exists(p=>Alongside(line.Start,line.End,p.Road.Start,p.Road.End,32)))continue;
                output.Add(line);
            }
            int inherited=output.Count;
            for(int family=0;family<2;family++)
            {
                var axis=family==0?along:cross;
                var lateral=family==0?cross:along;
                var limits=SpanAlong(shape,focus,lateral);
                float u=Along(focus,at.Point,lateral);
                float near=Mathf.Clamp(u,limits.min-30,limits.max+30);
                var size=new DistrictSize(t,focus,basis.Road.type,d);
                float interval=family==0?size.Depth:size.Length;
                // Match the nearest street or a neighboring district's crossing.
                if(family==1)
                {
                    foreach(var node in basis.Junctions)
                    {
                        float v=Along(focus,node.Point,lateral);
                        if(v>=limits.min&&v<=limits.max&&Math.Abs(v)<interval){near=v;break;}
                    }
                }
                // Match through routes where the neighboring plan meets this
                // boundary. Shift the row, not the bearing of the next leg.
                float bestOffset=interval*.5f;
                float shift=0;
                foreach(var neighbor in city.districts)
                {
                    if(neighbor==d||!Land.Bounds(neighbor.Shape).Overlaps(box.Expanded(40)))continue;
                    foreach(var street in neighbor.streets)
                    {
                        if(street.type!=RoadType.Collector||Math.Abs(Vector2.Dot(Axis(street.Start,street.End),axis))<.97f)continue;
                        var end=DistanceSquared(street.Start,focus)<DistanceSquared(street.End,focus)?street.Start:street.End;
                        if(!box.Expanded(40).Contains(end))continue;
                        float across=Along(focus,end,lateral)-near;
                        float offset=across-Mathf.Round(across/interval)*interval;
                        if(Math.Abs(offset)>=bestOffset)continue;
                        bestOffset=Math.Abs(offset);shift=offset;
                    }
                }
                near+=shift;
                for(int side=-1;side<=1;side+=2)
                {
                    float u0=near;
                    for(int k=0;k<=1+(limits.max-limits.min)/55;k++)
                    {
                        if(k>0)
                        {
                            var from=Move(focus,lateral,u0);
                            var local=new DistrictSize(t,from,basis.Road.type,d);
                            u0+=side*Math.Max(60,family==0?local.Depth:local.Length);
                        }
                        if(side<0&&u0<limits.min||side>0&&u0>limits.max)break;
                        if(k==0&&side>0||u0<limits.min||u0>limits.max)continue;
                        foreach(var (a,b) in CutLine(shape,Move(focus,lateral,u0),axis))
                        {
                            var mid=Middle(a,b);
                            float length=(float)Math.Sqrt(DistanceSquared(a,b));
                            bool trunk=length>=230&&Math.Abs(u0)<interval*.53f;
                            bool exists=false;
                            foreach(var path in access)
                            {
                                var here=path.Nearest(mid);
                                if(Math.Abs(Vector2.Dot(here.Direction,axis))<.88f)continue;
                                double dist=DistanceSquared(mid,here.Point);
                                if(dist<36*36){exists=true;break;}
                                if(Major(Role(path))&&dist<190*190)trunk=false;
                            }
                            if(exists)continue;
                            float gap=Mathf.Lerp(150,330,d.phase);
                            if(trunk)
                            {
                                foreach(var other in city.districts)
                                {
                                    if(other==d)continue;
                                    if(!Array.Exists(other.streets,line=>line.type==RoadType.Collector&&
                                        Alongside(a,b,line.Start,line.End,gap)))continue;
                                    trunk=false;break;
                                }
                            }
                            if(trunk&&output.Exists(line=>line.type==RoadType.Collector&&
                                Alongside(a,b,line.Start,line.End,gap)))trunk=false;
                            // Preserve a continuous collector but allow breaks
                            // in local streets for larger lots and uneven blocks.
                            var type=trunk?RoadType.Collector:RoadType.LocalStreet;
                            int n=Math.Max(1,(int)Math.Ceiling(length/Math.Max(100,interval*1.7f)));
                            for(int j=0;j<n;j++)
                            {
                                var first=Move(a,axis,length*j/n);
                                var last=Move(a,axis,length*(j+1)/n);
                                var center=Middle(first,last);
                                if(!t.Limits.ContainsSegment(first,last)||map.WaterKind(center.X,center.Z)!=0||
                                    Math.Abs(map.GroundHeight(first)-map.GroundHeight(last))>length/n*.11)continue;
                                float width=ReservedWidth(type);
                                if(CrossesBank(first,last,width)||!ReservationFree(first,last,width))continue;
                                bool retained=false;
                                for(int slot=0;slot<inherited;slot++)
                                    if(Alongside(first,last,output[slot].Start,output[slot].End,40)){retained=true;break;}
                                if(retained)continue;
                                var line=LineBetween(first,last,type,trunk?"Collector across neighborhood":"Future neighborhood street");
                                if(!trunk&&d.phase>.28f&&Land.Roll(SiteSeed(center)^t.LayoutSeed)<.24f)
                                {
                                    var bend=Move(center,lateral,(SiteSeed(center)%2==0?-1:1)*Math.Min(23,length/n*.12f));
                                    if(d.Contains(bend)&&!CrossesBank(first,bend,width)&&!CrossesBank(bend,last,width))
                                    {line.curved=true;line.bendX=bend.X;line.bendZ=bend.Z;}
                                }
                                output.Add(line);
                            }
                            yield return 0;
                        }
                    }
                }
            }
            d.streets=output.ToArray();
            d.designed=city.review;
        }
    }
}

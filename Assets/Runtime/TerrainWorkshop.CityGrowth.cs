using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Clipper2Lib;
using UnityEngine;
using Shape=ProjectCounty.Foundation.BlockDisplay.Shape;

namespace ProjectCounty.Foundation
{
    public sealed partial class TerrainWorkshop
    {
        const int Master=0,Neighborhoods=1,Subdivisions=2,LocalPlans=3,Pressure=4,Widening=5;
        static readonly string[] GrowthLayers={"Arterial master plan","Neighborhoods","Subdivisions",
            "Neighborhood street plans","Development pressure","Future widening"};
        static readonly Color[] DistrictColors={
            new Color32(75,212,212,255),new Color32(253,190,94,255),new Color32(170,157,255,255),
            new Color32(142,215,109,255),new Color32(248,151,182,255),new Color32(105,175,251,255)
        };
        static readonly Color Approach=new Color32(255,117,95,255),CollectorInk=new Color32(99,225,238,255);
        static readonly Color[] ProgressColors={new Color32(185,161,255,255),new Color32(77,174,255,255),
            new Color32(255,195,75,255),new Color32(90,238,157,255),new Color32(59,188,188,255),
            new Color32(255,118,118,255)};
        static readonly string[] ProgressNames={"Planned","Approved","Building","Open","Filled","Deferred"};
        static readonly Color[] PressureColors={new Color32(104,168,212,255),new Color32(107,215,172,255),
            new Color32(255,201,94,255),new Color32(255,108,83,255)};
        int growthMask,growthLegend;
        readonly ConditionalWeakTable<FarmRing[],Shape> growthShapes=new();
        readonly List<(Vector3 p,int id,int pressure,Color color)> growthLabels=new();
        (CityCorridor corridor,string town)? growthPick;
        bool GrowthOn(int i)=>(growthMask&(1<<i))!=0;
        static Color GrowthColor(int i)=>i switch {
            Master=>Approach,Neighborhoods=>DistrictColors[0],Subdivisions=>ProgressColors[0],
            LocalPlans=>Gold,Pressure=>PressureColors[2],_=>ReservedStreet
        };
        static Color PressureInk(int lots)=>PressureColors[lots==0?0:lots<4?1:lots<9?2:3];

        void ToggleGrowth(int i)
        {
            growthMask^=1<<i;
            if(GrowthOn(i))growthLegend=i;
            else if(!GrowthOn(growthLegend))
                for(int k=0;k<GrowthLayers.Length;k++)if(GrowthOn(k)){growthLegend=k;break;}
        }

        void DrawGrowthLegend(float x,float y,float width)
        {
            Fill(new Rect(x+12,y,width-24,1),Line);
            if(growthMask==0)
            {
                Text(new Rect(x+12,y,width-24,38),"Select layers to inspect a growing city.",12,Muted);
                return;
            }
            if((growthMask&(growthMask-1))!=0)
            {
                var next=new Rect(x+width-69,y+1,57,26);
                if(Hit(next))
                {
                    do growthLegend=(growthLegend+1)%GrowthLayers.Length;while(!GrowthOn(growthLegend));
                }
                Text(next,"Next",12,Paper,TextAnchor.MiddleCenter,true);
            }
            Text(new Rect(x+12,y+2,width-82,26),GrowthLayers[growthLegend],12,Accent,bold:true);
            int key=0;
            string hint;
            switch(growthLegend)
            {
                case Master:
                    Key("Arterial",Approach);Key("Collector",CollectorInk);
                    Key("Reserved",ReservedStreet);Key("Direction",Muted);
                    Key("Planned",Gold);Key("Open",Paper);
                    hint="Dashed routes are unbuilt.";
                    break;
                case Neighborhoods:
                    for(int i=0;i<6;i++)Key("N"+(i+1),DistrictColors[i]);
                    hint="Existing and surveyed properties.";
                    break;
                case Subdivisions:
                    for(int i=0;i<3;i++)Key(ProgressNames[i],ProgressColors[i]);
                    Key("Vacant",ProgressColors[3]);Key("Occupied",ProgressColors[4]);Key("Unavailable",ProgressColors[5]);
                    hint="Zoom in for lot lines and acreage.";
                    break;
                case LocalPlans:
                    Key("Future street",Gold);Key("Collector",CollectorInk);
                    for(int i=0;i<4;i++)Key(ProgressNames[i],ProgressColors[i]);
                    hint="Solid lines show completed streets.";
                    break;
                case Pressure:
                    Key("Covered",PressureColors[0]);Key("1–3",PressureColors[1]);
                    Key("4–8",PressureColors[2]);Key("9 or more",PressureColors[3]);
                    Key("Queued",ProgressColors[1]);
                    hint="Homes needed on each developed area.";
                    break;
                default:
                    Key("Protected",ReservedStreet);Key("Two lanes",Paper);
                    Key("Planned",Gold);Key("Future edges",CollectorInk);
                    hint="Six-lane space includes both verges.";
                    break;
            }
            Text(new Rect(x+12,y+92,width-24,27),hint,12,Muted);

            void Key(string label,Color color)
            {
                float left=x+13+(key%2)*144,top=y+28+21*(key/2);
                Fill(new Rect(left,top+8,15,4),color);
                Text(new Rect(left+22,top,120,21),label,12,Paper);
                key++;
            }
        }

        // Outlines are immutable after publication. Weak keys let the renderer
        // reuse triangulation until a footprint changes or the world unloads.
        void DrawGrowthOverlay(Func<MapPoint,Vector3> project,Action<Shape,Color,float> paint,
            Action<Paths64,Color,bool,float> rings)
        {
            growthLabels.Clear();growthPick=null;
            var pointer=new Vector2(Event.current.mousePosition.x,Screen.height-Event.current.mousePosition.y);
            float nearest=9*uiScale;
            foreach(var town in map.Towns.Towns.Values)
            {
                var city=town.Development;
                var limits=town.Limits;
                if(!Visible(new MapPoint(limits.minX,limits.minZ),new MapPoint(limits.maxX,limits.maxZ),600))continue;
                if(GrowthOn(Neighborhoods)||GrowthOn(Pressure))
                foreach(var a in map.Towns.NeighborhoodAreas(town))
                {
                    var d=city.districts.Find(district=>district.id==a.neighborhood);
                    var color=DistrictColors[(d.id-1)%DistrictColors.Length];
                    var tint=GrowthOn(Pressure)?PressureInk(d.pressure):color;
                    var border=GrowthOn(Neighborhoods)?color:d.committed>0?ProgressColors[1]:tint;
                    Area(a.boundary,a.Shape,tint,border,GrowthOn(Pressure)?.40f:.24f,false,1.8f);
                    var p=project(a.label.Point);
                    if(p.z>0&&range<7500&&p.x>20&&p.x<Screen.width-20&&p.y>20&&p.y<Screen.height-20)
                        growthLabels.Add((p,d.id,d.pressure,border));
                }
                if(GrowthOn(Subdivisions))
                foreach(var s in city.subdivisions)
                {
                    if(s.stage==SubdivisionStage.Deferred)continue;
                    var color=ProgressColors[(int)s.stage];
                    bool lines=range<Mathf.Clamp(3200*Mathf.Sqrt(s.lotAcres),1550,5400);
                    if(lines)
                    {
                        foreach(var lot in s.lots)
                        {
                            var tint=s.Built?ProgressColors[lot.occupied?4:string.IsNullOrEmpty(lot.unavailable)?3:5]:color;
                            var edge=lot.site.parcel.boundary;
                            Area(edge,lot.Shape,tint,new Color(.93f,1,.97f,.9f),
                                GrowthOn(Pressure)?.10f:s.Built?.28f:.35f,false,1.05f);
                        }
                    }
                    Area(s.boundary,s.Shape,color,color,lines?0:s.Built?.25f:.37f,!s.Built,2.35f);
                }
                if(GrowthOn(LocalPlans))
                {
                    foreach(var d in city.districts)
                    foreach(var line in d.streets)
                        Route(line,line.type==RoadType.Collector?CollectorInk:Gold,true,1.6f);
                    foreach(var s in city.subdivisions)
                    {
                        if(s.stage==SubdivisionStage.Deferred)continue;
                        foreach(var line in s.streets)Route(line,ProgressColors[(int)s.stage],!s.Built,3);
                    }
                }
                if(!GrowthOn(Master)&&!GrowthOn(Widening))continue;
                foreach(var c in city.corridors)
                {
                    var line=c.line;
                    bool open=c.stage==CorridorStage.Established;
                    bool reserved=c.stage==CorridorStage.Reserved;
                    bool staged=open&&map.Roads.Roads.TryGetValue(line.builtId,out var path)&&path.Road.stagedArterial;
                    bool widen=GrowthOn(Widening)&&line.type==RoadType.Arterial&&(reserved||staged);
                    if(!widen&&!GrowthOn(Master))continue;
                    Color role=line.type==RoadType.Arterial?Approach:CollectorInk;
                    Color edge=c.stage switch {
                        CorridorStage.Direction=>Muted,CorridorStage.Planned=>Gold,
                        CorridorStage.Reserved=>ReservedStreet,_=>Paper
                    };
                    Route(line,widen?(open?Paper:Gold):role,!open,open?4:2.4f,c,town.Name,widen,edge);
                }
            }

            bool Visible(MapPoint a,MapPoint b,float padding)
            {
                var box=new Bounds(a.RelativeTo(origin,TerrainMap.MinHeight),Vector3.zero);
                box.Encapsulate(b.RelativeTo(origin,TerrainMap.MaxHeight));
                box.Expand(new Vector3(padding*2,0,padding*2));
                return GeometryUtility.TestPlanesAABB(overlayFrustum,box);
            }
            void Area(FarmRing[] key,Paths64 outline,Color color,Color border,float alpha,bool dash,float width)
            {
                var box=FarmPlotGeometry.Bounds(outline);
                if(!Visible(new MapPoint(box.Left,box.Bottom),new MapPoint(box.Right,box.Top),2))return;
                if(!growthShapes.TryGetValue(key,out var shape))
                {shape=new Shape(outline);growthShapes.Add(key,shape);}
                if(alpha>0)paint(shape,color,alpha);
                rings(outline,new Color(0,0,0,.54f),dash,(width+1.8f)*uiScale);
                rings(outline,border,dash,width*uiScale);
            }
            void Route(PlannedStreet line,Color color,bool dash,float width,CityCorridor corridor=null,
                string town=null,bool widen=false,Color edge=default)
            {
                if(!Visible(line.Start,line.End,line.curved?120:32))return;
                var road=new RoadRecord{x0=line.x0,z0=line.z0,x1=line.x1,z1=line.z1,curved=line.curved,
                    bendX=line.bendX,bendZ=line.bendZ};
                float length=line.End.RelativeTo(line.Start).magnitude;
                int n=Mathf.Clamp(Mathf.CeilToInt(length/Mathf.Max(16,range*.018f)),line.curved?8:1,48);
                Vector3 last=default,left=default,right=default;
                for(int i=0;i<=n;i++)
                {
                    double t=(double)i/n;
                    road.lateralOffset=0;
                    var p=project(RoadNetwork.Center(road,t));
                    if(widen)
                    {
                        road.lateralOffset=-RoadProfile.ArterialSetback;
                        var a=project(RoadNetwork.Center(road,t));
                        road.lateralOffset=RoadProfile.ArterialSetback;
                        var b=project(RoadNetwork.Center(road,t));
                        if(i>0)
                        {
                            GL.Color(new Color(.18f,.56f,1,.52f));
                            Quad(left,a,b,right);
                            Stroke(left,a,CollectorInk,1.8f*uiScale);
                            Stroke(right,b,CollectorInk,1.8f*uiScale);
                        }
                        left=a;right=b;
                    }
                    if(i>0&&last.z>0&&p.z>0)
                    {
                        Stroke(last,p,Ink,(width+1.8f)*uiScale,dash);
                        Stroke(last,p,color,width*uiScale,dash);
                        if(corridor!=null)
                        {
                            if(!widen&&(i==n||i==1))
                            {
                                Dot(i==1?last:p,edge,4.2f*uiScale);
                                if(i==n&&i==1)Dot(p,edge,4.2f*uiScale);
                            }
                            Vector2 delta=pointer-(Vector2)last,ab=p-last;
                            float distance=(delta-ab*Mathf.Clamp01(Vector2.Dot(delta,ab)/Mathf.Max(.01f,ab.sqrMagnitude))).magnitude;
                            if(distance<nearest){nearest=distance;growthPick=(corridor,town);}
                        }
                    }
                    last=p;
                }
            }
        }

        void DrawGrowthInspection()
        {
            if(Event.current.type!=EventType.Repaint||debugOptions||labOpen)return;
            var occupied=new List<Rect>();
            foreach(var (point,id,pressure,color) in growthLabels)
            {
                var p=new Vector2(point.x,Screen.height-point.y)/uiScale;
                var label=GrowthOn(Pressure)?(pressure>0?$"N{id}  ·  {pressure} needed":$"N{id}  ·  Covered"):"N"+id;
                float width=Mathf.Max(44,TextWidth(label,12,true)+18);
                var badge=new Rect(p.x-width*.5f,p.y-11,width,22);
                if(OnInterface(p)||OnInterface(badge.min)||OnInterface(badge.max)||
                    OnInterface(new Vector2(badge.xMax,badge.yMin))||OnInterface(new Vector2(badge.xMin,badge.yMax))||
                    occupied.Exists(r=>r.Overlaps(badge)))continue;
                occupied.Add(badge);
                Fill(badge,Ink,4);
                Text(badge,label,12,color,TextAnchor.MiddleCenter,true);
            }
            var mouse=Event.current.mousePosition;
            if(!hoverOnMap||OnInterface(mouse)||measureStart.HasValue||DrawingExpansion||
                streetPlanOverlay&&streetPick.HasValue)return;
            string title,row,detail,lotInfo=null,standard=null;
            if(growthPick.HasValue)
            {
                var (c,city)=growthPick.Value;
                title=city+"  ·  "+c.line.type;
                row=c.stage+"  ·  "+c.purpose;
                detail=c.line.width>0&&c.stage is CorridorStage.Established or CorridorStage.Reserved?
                    $"Corridor width  {c.line.width/.3048f:N0} ft":"Long-range guidance only";
            }
            else
            {
                if(!GrowthOn(Neighborhoods)&&!GrowthOn(Pressure)&&!GrowthOn(Subdivisions)&&!GrowthOn(LocalPlans))return;
                var town=map.Towns.At(hoveredPoint);
                if(town==null)return;
                var city=town.Development;
                var s=GrowthOn(Subdivisions)||GrowthOn(LocalPlans)?
                    city.subdivisions.Find(a=>a.stage!=SubdivisionStage.Deferred&&a.Contains(hoveredPoint)):null;
                if(s!=null)
                {
                    title=$"N{s.district}  ·  Subdivision {s.id}  ·  {s.stage}";
                    row=$"{s.capacity} lots  ·  {s.acres:N2} ac  ·  {s.occupied} occupied";
                    standard=$"Phase range {s.minimumLot:0.##}–{s.maximumLot:0.##} ac at survey";
                    detail=$"Target {s.lotAcres:0.##} ac  ·  Average {s.acres/s.capacity:0.##} ac";
                    var lot=Array.Find(s.lots,l=>FarmPlotGeometry.Contains(l.Shape,hoveredPoint));
                    if(lot!=null)
                    {
                        string status=s.Built?(lot.occupied?"Occupied":string.IsNullOrEmpty(lot.unavailable)?"Vacant":"Unavailable"):s.stage.ToString();
                        lotInfo=$"Lot {lot.site.parcel.lotId}  ·  {lot.acres:0.##} ac  ·  {status}";
                        if(!string.IsNullOrEmpty(lot.unavailable))detail=lot.unavailable;
                        else if(!string.IsNullOrEmpty(lot.exception))lotInfo+="  ·  "+lot.exception;
                    }
                }
                else
                {
                    var a=Array.Find(map.Towns.NeighborhoodAreas(town),area=>area.Contains(hoveredPoint));
                    if(a==null)return;
                    var d=city.districts.Find(area=>area.id==a.neighborhood);
                    title=$"{town.Name}  ·  N{d.id}  ·  {a.developedAcres:N1} acres";
                    row=$"{d.homes+d.ruralHomes} buildings  ·  {d.jobs} job-supported homes";
                    detail=$"{d.forecast} forecast  ·  {d.committed} queued  ·  {d.pressure} needed";
                    standard=$"Phase range {d.minimumLot:0.##}–{d.maximumLot:0.##} ac  ·  Target {d.lotAcres:0.##} ac";
                    lotInfo=$"{a.vacant} vacant  ·  {a.planned} planned  ·  {a.blocked} unavailable";
                }
            }
            const float w=360;
            float h=82+(lotInfo==null?0:23)+(standard==null?0:23);
            float x=mouse.x+18,y=mouse.y+18;
            if(x+w>Screen.width/uiScale-Edge||overlaysOpen&&overlayPanel.Overlaps(new Rect(x,y,w,h)))x=mouse.x-w-16;
            if(y+h>Screen.height/uiScale-Edge)y=mouse.y-h-16;
            x=Mathf.Max(x,Edge);
            Frame(new Rect(x,y,w,h));
            Text(new Rect(x+12,y+5,w-24,24),title,13,Accent,bold:true);
            Text(new Rect(x+12,y+29,w-24,21),row,12,Paper);
            Text(new Rect(x+12,y+50,w-24,24),detail,12,Muted);
            if(standard!=null)Text(new Rect(x+12,y+73,w-24,24),standard,12,Muted);
            if(lotInfo!=null)Text(new Rect(x+12,y+(standard==null?73:96),w-24,24),lotInfo,12,Accent);
        }
    }
}

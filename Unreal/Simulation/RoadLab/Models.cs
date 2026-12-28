using System;
using System.Collections.Generic;

namespace RoadLab;

public sealed record Knob(string Id,string Group,string Label,string Help,string Unit,double Min,double Max,double Step,double Default);
public readonly record struct XY(double X,double Z);
public sealed record LandAction(int Review,int Holding,string Owner,string Purpose,string Outcome,double Pressure,double Acres,double Compensation,int Road);
public sealed record HoldingView(int Id,string Use,string Owner,int Since,bool Claimed,bool Released,bool WillSell,bool Consent,
    double Pressure,double Acres,double Remaining,double Taken,double Compensation,string Response,int Sales,XY[][] Rings,int Holder,int Family,int Generation,int Inherited,int Joint,int Origin,XY[][] Original);
public sealed record TrafficView(int Road,int Trips,int Forecast,int Capacity,string Surface,string Decision,int ExtraWidth,int Side);
public sealed record Upgrade(int Review,int Road,int Trips,int Capacity,string Action);
public sealed record DistrictView(int Id,int Started,double Acres,int Planned,int Open,int Homes,double Mix,string Layout,XY[][] Rings);
public sealed record Transfer(int Review,int Parcel,int Family,int Previous,int Holder,string Outcome,double Acres);

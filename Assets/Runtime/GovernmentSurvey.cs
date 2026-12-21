using System;
using System.Collections.Generic;
using Clipper2Lib;
using Area=ProjectCounty.Foundation.JurisdictionMap.Area;

namespace ProjectCounty.Foundation
{
    // Geography belongs to the survey. Government follows the live town
    // limits, and residents always belong to their physical home address.
    public sealed class GovernmentSurvey
    {
        public readonly struct Address
        {
            public readonly StateSurvey.State State;
            public readonly Area County,City;
            public readonly TownSimulation.Town Town;
            public string Authority=>Town?.Name??County?.Name;
            public string Provider=>County?.Name;

            internal Address(StateSurvey.State state,Area county,Area city,TownSimulation.Town town)
            {
                State=state;County=county;City=city;Town=town;
            }
        }

        public readonly struct Totals
        {
            public readonly double Land,Water;
            public readonly int Incorporated,Unincorporated;
            public int Residents=>Incorporated+Unincorporated;
            public double Density=>Land>0?Residents/Land:0;

            internal Totals(double land,double water,int incorporated=0,int unincorporated=0)
            {
                Land=land;Water=water;
                Incorporated=incorporated;Unincorporated=unincorporated;
            }
        }

        readonly TerrainMap map;
        readonly Dictionary<string,Totals> surfaces=new();
        readonly Dictionary<string,Totals> ruralSurfaces=new();
        JurisdictionMap catalog;
        int developed;

        public GovernmentSurvey(TerrainMap map)=>this.map=map??throw new ArgumentNullException(nameof(map));

        public Address At(MapPoint point)
        {
            var county=map.Jurisdictions.CountyAt(point);
            var city=map.Jurisdictions.CityAt(point);
            var town=city==null?null:map.Towns.InArea(city.Id);
            return new Address(map.World?.States?.StateFor(county),county,city,town);
        }

        public Area FoundingCounty(Area city)
        {
            if(city==null||!city.IsCity)return null;
            return map.Jurisdictions.Find(city.CountyId)??
                map.Jurisdictions.CountyAt(map.Towns.InArea(city.Id)?.Center??city.Label);
        }

        public Totals Nation()=>Aggregate(null);
        public Totals State(StateSurvey.State state)=>state==null?default:Aggregate(state);

        Totals Aggregate(StateSurvey.State state)
        {
            double land=0,water=0;
            int incorporated=0,unincorporated=0;
            foreach(var county in map.Jurisdictions.Areas)
            {
                if(county.IsCity||state!=null&&map.World?.States?.StateFor(county)!=state)continue;
                var district=County(county);
                land+=district.Land;
                water+=district.Water;
                incorporated+=district.Incorporated;
                unincorporated+=district.Unincorporated;
            }
            // Older custom maps can leave homes outside all county limits.
            if(state==null)
            {
                var outside=map.Towns.CountyCensus("");
                incorporated+=outside.Incorporated;
                unincorporated+=outside.Unincorporated;
            }
            return new Totals(land,water,incorporated,unincorporated);
        }

        public Totals County(Area county)
        {
            if(county==null||county.IsCity)return default;
            var area=Surface(county);
            var count=map.Towns.CountyCensus(county.Id);
            return new Totals(area.Land,area.Water,count.Incorporated,count.Unincorporated);
        }

        public Totals City(Area city)
        {
            if(city==null||!city.IsCity)return default;
            var area=Surface(city);
            var town=map.Towns.InArea(city.Id);
            return town!=null?new Totals(area.Land,area.Water,town.Residents):
                new Totals(area.Land,area.Water,0,map.Towns.SurveyedResidents(city.Id));
        }

        public Totals Unincorporated(Area county)
        {
            if(county==null||county.IsCity)return default;
            var total=County(county);
            // Founding a surveyed town changes its status without moving a vertex.
            if(developed!=map.Towns.Towns.Count)
            {
                ruralSurfaces.Clear();
                developed=map.Towns.Towns.Count;
            }
            if(!ruralSurfaces.TryGetValue(county.Id,out var rural))
            {
                double land=total.Land,water=total.Water;
                foreach(var site in map.Jurisdictions.RelatedAreas(county))
                {
                    if(map.Towns.InArea(site.Id)==null)continue;
                    var area=Surface(site);
                    double share=1;
                    if(map.Jurisdictions.RelatedAreas(site).Count>1)
                    {
                        var shape=TownSimulation.MunicipalShape(site);
                        var overlap=Clipper.Intersect(shape,TownSimulation.MunicipalShape(county),FillRule.NonZero);
                        share=Math.Clamp(Math.Abs(Clipper.Area(overlap)/Clipper.Area(shape)),0,1);
                    }
                    land-=area.Land*share;
                    water-=area.Water*share;
                }
                ruralSurfaces[county.Id]=rural=new Totals(Math.Max(0,land),Math.Max(0,water));
            }
            return new Totals(rural.Land,rural.Water,0,total.Unincorporated);
        }

        Totals Surface(Area area)
        {
            if(catalog!=map.Jurisdictions)
            {
                catalog=map.Jurisdictions;
                surfaces.Clear();
                ruralSurfaces.Clear();
                if(map.World is { } world&&map.BaseJurisdictions==world.Counties)
                {
                    double miles=(double)world.Recipe.ExtentMiles/WorldAtlas.Size;
                    double unit=miles*miles/255;
                    for(int i=0;i<world.CountyCoverage.Length;i++)
                    {
                        var coverage=world.CountyCoverage[i];
                        surfaces.Add("county-"+i,new Totals(coverage.Dry*unit,coverage.Wet*unit));
                    }
                }
            }
            if(surfaces.TryGetValue(area.Id,out var cached))return cached;
            // A hamlet can be smaller than a single atlas cell. Estimate
            // the water fraction within the actual polygon at local scale,
            // preserving its exact total area. Classic maps have no atlas.
            area=catalog.Find(area.Id)??area;
            int side=area.IsCity?48:128;
            double dx=(area.maxX-area.minX)/side,dz=(area.maxZ-area.minZ)/side;
            int samples=0,wet=0;
            for(int z=0;z<side;z++)
            for(int x=0;x<side;x++)
            {
                var point=new MapPoint(area.minX+(x+.5)*dx,area.minZ+(z+.5)*dz);
                if(!area.Contains(point))continue;
                samples++;
                if(map.WaterKind(point.X,point.Z)!=0)wet++;
            }
            double water=area.SquareMiles*wet/Math.Max(1,samples);
            return surfaces[area.Id]=new Totals(area.SquareMiles-water,water);
        }
    }
}

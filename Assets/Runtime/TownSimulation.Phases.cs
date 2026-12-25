using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public sealed partial class TownSimulation
    {
        // A small pressure field per developed job market keeps survey workers
        // and the ground shader independent of the number of jobs and homes.
        // Each published field is immutable. The catalog and town share a
        // reference to the current field, never the original world survey.
        internal sealed class PhaseField
        {
            internal readonly int Width,Height;
            internal readonly float[] Values;
            readonly double left,bottom,dx,dz;

            internal PhaseField(JurisdictionMap.Area city)
            {
                left=city.minX;bottom=city.minZ;
                Width=Resolution(city.maxX-left);
                Height=Resolution(city.maxZ-bottom);
                dx=(Width-1)/(city.maxX-left);
                dz=(Height-1)/(city.maxZ-bottom);
                Values=new float[Width*Height];
                static int Resolution(double span)=>Math.Clamp((int)Math.Ceiling(span/28),8,160)+1;
            }

            void Add(MapPoint point,double radius,float strength)
            {
                double cx=(point.X-left)*dx,cz=(point.Z-bottom)*dz;
                double rx=radius*dx,rz=radius*dz;
                int x0=Math.Max(0,(int)Math.Ceiling(cx-rx)),x1=Math.Min(Width-1,(int)(cx+rx));
                int z0=Math.Max(0,(int)Math.Ceiling(cz-rz)),z1=Math.Min(Height-1,(int)(cz+rz));
                for(int z=z0;z<=z1;z++)
                for(int x=x0;x<=x1;x++)
                {
                    double u=(x-cx)/rx,v=(z-cz)/rz;
                    double weight=1-u*u-v*v;
                    if(weight>0)Values[z*Width+x]+=strength*(float)(weight*weight);
                }
            }

            // Keep the four samples and interpolation order in CityPhases.cginc.
            internal float Sample(MapPoint point)
            {
                float x=Math.Clamp((float)((point.X-left)*dx),0,Width-1);
                float z=Math.Clamp((float)((point.Z-bottom)*dz),0,Height-1);
                int i=Math.Min((int)x,Width-2),j=Math.Min((int)z,Height-2);
                int k=j*Width+i;
                return Mathf.Lerp(Mathf.Lerp(Values[k],Values[k+1],x-i),
                    Mathf.Lerp(Values[k+Width],Values[k+Width+1],x-i),z-j);
            }

            // Each changed sample can affect its four neighboring cells.
            // Keep vacant plans in other parts of a large city undisturbed.
            internal static FarmBounds? ChangedBounds(PhaseField before,PhaseField after)
            {
                var grid=after??before;
                if(grid==null)return null;
                int x0=grid.Width,z0=grid.Height,x1=-1,z1=-1;
                for(int i=0;i<grid.Values.Length;i++)
                {
                    if((before?.Values[i]??0)==(after?.Values[i]??0))continue;
                    int x=i%grid.Width,z=i/grid.Width;
                    x0=Math.Min(x0,x);x1=Math.Max(x1,x);
                    z0=Math.Min(z0,z);z1=Math.Max(z1,z);
                }
                if(x1<0)return null;
                return new FarmBounds(grid.left+(x0-1)/grid.dx,grid.bottom+(z0-1)/grid.dz,
                    grid.left+(x1+1)/grid.dx,grid.bottom+(z1+1)/grid.dz);
            }

            // A single update can change several distant job centers. The
            // bounding rectangle is a broad filter, not proof that every
            // block between those centers has a new zoning value.
            internal static bool Affects(FarmBounds box,PhaseField before,PhaseField after)
            {
                var grid=after??before;
                if(grid==null)return false;
                if(before!=null&&after!=null&&(before.Width!=after.Width||before.Height!=after.Height||
                    before.left!=after.left||before.bottom!=after.bottom||before.dx!=after.dx||before.dz!=after.dz))
                    return true;
                int x0=Math.Clamp((int)Math.Floor((box.Left-grid.left)*grid.dx),0,grid.Width-1);
                int x1=Math.Clamp((int)Math.Ceiling((box.Right-grid.left)*grid.dx),0,grid.Width-1);
                int z0=Math.Clamp((int)Math.Floor((box.Bottom-grid.bottom)*grid.dz),0,grid.Height-1);
                int z1=Math.Clamp((int)Math.Ceiling((box.Top-grid.bottom)*grid.dz),0,grid.Height-1);
                for(int z=z0;z<=z1;z++)
                for(int x=x0;x<=x1;x++)
                {
                    int index=z*grid.Width+x;
                    if((before?.Values[index]??0)!=(after?.Values[index]??0))return true;
                }
                return false;
            }

            internal static PhaseField Build(Town town)
            {
                PhaseField field=null;
                foreach(var job in town.Employers)
                {
                    // A proposed settlement starts on the founding employer's
                    // network. Existing cities need a real path to a city road.
                    if(town.roads.Count>0&&!town.roads.Exists(job.Network.Contains))continue;
                    field??=new PhaseField(town.Limits);
                    // Workplaces concentrate growth around their actual sites.
                    // Larger employers sustain a wider, denser center.
                    float demand=job.Pull*.01f;
                    field.Add(job.Point,job.Reach*(.32+.18*demand),
                        demand*(1+Mathf.Sqrt(job.Households/24f)));
                }
                if(field==null)return null;

                // Count complete groups of eight households in settlement
                // order, including units in redeveloped buildings. This keeps
                // block plans stable between milestones and reproduces the
                // same field after a reload or a multiplayer snapshot.
                int remaining=town.StreetHouseholds/8*8;
                foreach(var home in town.homes)
                {
                    if(remaining==0)break;
                    int units=Math.Min(remaining,Town.Units(home.type));
                    remaining-=units;
                    if(Appeal(town.Employers,home.Point,home.parcel?.roadId??0)<1)continue;
                    field.Add(home.Point,215,units/20f);
                }
                return field;
            }
        }

        public sealed partial class Town
        {
            internal Employer[] PhaseEmployers;
            internal (int groups,int upgrades) PhaseHousing;
            internal (int,int) CurrentPhaseHousing=>(StreetHouseholds/8,StreetHouseholds-homes.Count);
        }

        internal int PhaseRevision {get;private set;}
        long phasePopulation=-1;

        void RefreshPhases(bool economyChanged)
        {
            if(!economyChanged&&phasePopulation==populationRevision)return;
            phasePopulation=populationRevision;
            bool rebind=false;
            foreach(var town in schedule)
            {
                var binding=town.Limits.LocalActivity;
                var published=map.Jurisdictions.Find(town.Limits.Id)?.LocalActivity;
                if(binding!=published)
                {
                    // Founding and replicated replacements have a fresh town
                    // and possibly a different boundary under the same ID.
                    rebind=true;
                    published=null;
                }
                if(town.Employers.Length==0&&published?.Field==null)continue;
                if(binding!=null&&town.PhaseEmployers==town.Employers&&town.PhaseHousing==town.CurrentPhaseHousing)continue;
                bool surveyed=town.PhaseEmployers!=null;
                town.PhaseEmployers=town.Employers;
                town.PhaseHousing=town.CurrentPhaseHousing;
                var next=PhaseField.Build(town);
                var previous=published?.Field;
                var area=PhaseField.ChangedBounds(previous,next);
                if(!area.HasValue)continue;
                if(surveyed)town.PlanDirty=true;
                if(town.Limits.LocalActivity==null)
                {
                    town.Limits=town.Limits.WithActivity();
                    rebind=true;
                }
                town.Limits.LocalActivity.Field=next;
                PhaseRevision++;
                town.Frontage.Invalidate(area.Value.Samples);
                if(town.Review!=null)town.Review.Invalidated=true;
                foreach(var block in Blocks)
                    if(block.Face.Box.Overlaps(area.Value)&&PhaseField.Affects(block.Face.Box,previous,next))
                        block.Invalidate("Local activity changed");
            }
            if(rebind)BoundaryChanged?.Invoke();
        }

#if UNITY_EDITOR || COUNTY_CAPTURE_SMOKE
        public static void VerifyEconomicPhases()
        {
            // Two centers in one city, a third disconnected site, a housing
            // milestone, and removal of employment without changing the seed.
            var terrain=new TerrainMap(manualRoadsOnly:true);
            var sim=terrain.Towns;
            var center=new MapPoint(12000,12000);
            var limits=terrain.BaseJurisdictions.TownLimits(1,center,900);
            var town=new Town(new TownRecord{id=1,x=center.X,z=center.Z,
                roads=new[]{7},homes=Array.Empty<TownHome>()},0,limits,terrain);
            sim.schedule.Add(town);
            sim.towns.Add(town.Id,town);
            var west=new MapPoint(center.X-560,center.Z);
            var east=new MapPoint(center.X+560,center.Z);
            var north=new MapPoint(center.X,center.Z+560);
            var access=new HashSet<int>{7};
            town.Employers=new[]{new Employer(west,IndustryKind.Plaza,access),
                new Employer(east,IndustryKind.Factory,access),new Employer(north,IndustryKind.Plaza,new HashSet<int>{8})};
            sim.RefreshPhases(true);
            var city=terrain.Jurisdictions.Find(limits.Id);
            var field=city.LocalActivity.Field;
            var separated=new PhaseField(limits);
            separated.Values[0]=separated.Values[^1]=1;
            FarmBounds Around(MapPoint point)=>new FarmBounds(point.X-15,point.Z-15,point.X+15,point.Z+15);
            if(!PhaseField.Affects(Around(west),null,field)||!PhaseField.Affects(Around(east),field,null)||
                PhaseField.Affects(Around(center),null,separated)||PhaseField.Affects(Around(west),field,field))
                throw new InvalidOperationException("Local activity invalidated an unchanged block or missed a job center.");
            float before=city.SettlementPhase(west);
            if(before>=limits.SettlementPhase(west)||city.SettlementPhase(east)>=limits.SettlementPhase(east)||
                city.SettlementPhase(north)!=limits.SettlementPhase(north)||limits.LocalActivity!=null)
                throw new InvalidOperationException("City phases ignored job access or altered the original survey.");
            town.Add(new TownHome{x=west.X+50,z=west.Z,type=HousingType.Apartment,parcel=new TownParcel{roadId=7}});
            sim.RefreshPhases(true);
            if(city.SettlementPhase(west)>=before||city.SettlementPhase(west)!=town.Limits.SettlementPhase(west))
                throw new InvalidOperationException("City phases did not track connected household density.");
            town.Employers=Array.Empty<Employer>();
            sim.RefreshPhases(true);
            if(city.SettlementPhase(west)!=limits.SettlementPhase(west))
                throw new InvalidOperationException("The city retained an inactive job center.");
        }
#endif
    }
}

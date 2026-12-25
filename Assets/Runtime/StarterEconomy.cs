using System;
using System.Collections.Generic;

namespace ProjectCounty.Foundation
{
    // Phase 1: deterministic monthly run rates, not individual agents or cash balances.
    // All numbers represent one aggregated establishment or road-connected market.
    public readonly struct WorkplaceEconomics
    {
        public readonly int Jobs,Households,HouseholdQuints;
        public readonly double Sales,Payroll,Inputs,Overhead,Goods,LocalGoods,ImportedGoods,ExportedGoods;
        public double Profit=>Sales-Payroll-Inputs-Overhead;
        internal WorkplaceEconomics(int jobs,double sales,double wage,double inputs,double overhead,
            double goods,double local,double imported,double exported)
        {
            Jobs=jobs;Sales=sales;Payroll=jobs*wage;Inputs=inputs;Overhead=overhead;
            Goods=goods;LocalGoods=local;ImportedGoods=imported;ExportedGoods=exported;
            // One household averages 1.25 workers; rent must fit 30% of expected wages.
            HouseholdQuints=jobs>0&&wage*1.25*.30>=StarterEconomy.MonthlyRent?jobs*4:0;
            Households=HouseholdQuints/5;
        }
    }

    public static class StarterEconomy
    {
        public const int MonthlyRent=900, FoodPerHousehold=60, ProcessorCapacityPerJob=1000;
        public const int GroceryCapacityPerJob=800, GroceryMaxJobs=12;
        public const double WholesalePrice=5, RetailPrice=10, ImportedWholesalePrice=5.5;
        public const double ExportContractShare=.8;

        // An outside-market contract provides the initial anchor. Local demand
        // adds sales up to capacity and any excess replaces, rather than duplicates,
        // exports. Jobs are based on the production volume and ability to pay wages.
        public static WorkplaceEconomics Processor(int capacityJobs,double localUnits)
        {
            double capacity=(double)Math.Max(0,capacityJobs)*ProcessorCapacityPerJob;
            double local=Math.Clamp(localUnits,0,capacity);
            double exports=Math.Min(capacity-local,capacity*ExportContractShare);
            double goods=local+exports;
            double contribution=goods*(WholesalePrice-1.3);
            int jobs=Math.Min(Math.Max(0,capacityJobs),Math.Min((int)Math.Ceiling(goods/ProcessorCapacityPerJob),
                (int)Math.Floor(contribution/(3200+250))));
            goods=Math.Min(goods,jobs*(double)ProcessorCapacityPerJob);
            local=Math.Min(local,goods);exports=goods-local;
            return new WorkplaceEconomics(jobs,goods*WholesalePrice,3200,goods*1.3,jobs*250,
                goods,local,0,exports);
        }
        // A store shares the customers of its connected market. Imports fill a
        // shortfall in local production. No customers means no operating jobs.
        public static WorkplaceEconomics Grocery(double requestedUnits,double localUnits)
        {
            double goods=Math.Clamp(requestedUnits,0,GroceryMaxJobs*GroceryCapacityPerJob);
            double local=Math.Clamp(localUnits,0,goods);
            double imported=goods-local;
            double sales=goods*RetailPrice,inputs=local*WholesalePrice+imported*ImportedWholesalePrice;
            int affordableJobs=(int)Math.Floor(Math.Max(0,sales-inputs)/(2400+200));
            int jobs=Math.Min(GroceryMaxJobs,Math.Min(affordableJobs,(int)Math.Floor(goods/GroceryCapacityPerJob)));
            return new WorkplaceEconomics(jobs,sales,2400,inputs,jobs*200,goods,local,imported,0);
        }
    }

    public sealed partial class TownSimulation
    {
        sealed class StarterMarket
        {
            internal long Homes;
            internal int Stores;
            internal double Capacity,LocalSales,StoreSales;
        }

        Dictionary<Workplace,WorkplaceEconomics> workplaceEconomy=new();
        internal event Action WorkplaceJobsChanged;
        internal float WorkplaceJobStrength(Workplace site)
        {
            if(!workplaceEconomy.TryGetValue(site,out var business))return 0;
            var profile=TownGrowthRules.Current.tuning.version_one.economy;
            return site.kind==IndustryKind.Grocery?Math.Min(.4f,business.HouseholdQuints*.01f):
                (site.kind==IndustryKind.Plaza?profile.factory_plaza:profile.factory).desirability*.01f*business.Jobs/ProcessorJobs(site.kind);
        }
        bool householdMarketDirty=true;
        internal void HouseholdMarketChanged()=>householdMarketDirty=true;

        public WorkplaceEconomics WorkplaceEconomy(Workplace workplace)
        {
            RefreshEconomy();
            return workplaceEconomy.TryGetValue(workplace,out var result)?result:default;
        }

        void RefreshStarterMarkets()
        {
            var previous=workplaceEconomy;
            workplaceEconomy=new Dictionary<Workplace,WorkplaceEconomics>(workplaces.Count);
            var markets=new Dictionary<int,StarterMarket>();
            var sites=new Dictionary<Workplace,StarterMarket>();
            StarterMarket Market(int road,bool create=true)
            {
                if(!map.Roads.Roads.TryGetValue(road,out var path))return null;
                int key=map.Roads.ComponentId(path);
                if(!markets.TryGetValue(key,out var market)&&create)markets[key]=market=new StarterMarket();
                return market;
            }

            foreach(var site in workplaces)
            {
                // Landmarks share the parcel and save format but have no market activity.
                if(site.kind is not (IndustryKind.Factory or IndustryKind.Plaza or IndustryKind.Grocery))continue;
                var market=Market(site.site.parcel.roadId);
                if(market==null)continue;
                sites.Add(site,market);
                if(site.kind==IndustryKind.Grocery)market.Stores++;
                else market.Capacity+=(double)ProcessorJobs(site.kind)*StarterEconomy.ProcessorCapacityPerJob;
            }
            if(workplaces.Exists(site=>site.kind==IndustryKind.Grocery))
                foreach(var town in schedule)
                    if(town.roads.Count>0&&Market(town.roads[0],false) is {} market&&market.Stores>0)
                        market.Homes+=town.HouseholdCount;
            foreach(var market in markets.Values)
            {
                market.StoreSales=Math.Min(market.Homes*(double)StarterEconomy.FoodPerHousehold,
                    market.Stores*(double)StarterEconomy.GroceryMaxJobs*StarterEconomy.GroceryCapacityPerJob);
                market.LocalSales=Math.Min(market.StoreSales,market.Capacity);
            }
            foreach(var pair in sites)
            {
                var site=pair.Key;var market=pair.Value;
                if(site.kind==IndustryKind.Grocery)
                    workplaceEconomy.Add(site,StarterEconomy.Grocery(market.StoreSales/market.Stores,market.LocalSales/market.Stores));
                else
                {
                    int jobs=ProcessorJobs(site.kind);
                    double share=jobs*(double)StarterEconomy.ProcessorCapacityPerJob/market.Capacity;
                    workplaceEconomy.Add(site,StarterEconomy.Processor(jobs,market.LocalSales*share));
                }
            }
            householdMarketDirty=false;
            bool changed=previous.Count!=workplaceEconomy.Count;
            if(!changed)foreach(var pair in workplaceEconomy)
                if(!previous.TryGetValue(pair.Key,out var old)||old.Jobs!=pair.Value.Jobs){changed=true;break;}
            if(changed)WorkplaceJobsChanged?.Invoke();
        }

        static int ProcessorJobs(IndustryKind kind)
        {
            var economy=TownGrowthRules.Current.tuning.version_one.economy;
            int capacity=(kind==IndustryKind.Plaza?economy.factory_plaza:economy.factory).households;
            return (capacity*5+3)/4;
        }
    }
}

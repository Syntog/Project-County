using System;
using System.Collections.Generic;
using UnityEngine;
using Object=UnityEngine.Object;

namespace ProjectCounty.Foundation
{
    public sealed partial class TownView
    {
        // Negative keys identify rural properties in the shared house and outline
        // queues. Both dwellings live under one transform, including after a rebase.
        sealed class RuralView
        {
            public RuralProperty Property;
            public TownSimulation.Claim[] Claims;
            public Transform Root;
            public MapPoint Center=>Property.homes[0].Point;
        }
        readonly Dictionary<int,RuralView> ruralViews=new();
        readonly List<RuralProperty> nearbyRural=new();
        readonly List<int> distantRural=new();
        readonly HashSet<int> outlinedRural=new();
        MapPoint ruralFocus;
        double ruralRadius=-1;

        void RuralAdded(RuralProperty _)=>ruralRadius=-1;

        // Check the loaded properties on selection and annexation. Newly
        // streamed homes join the same one-parcel-per-frame outline queue.
        void IncludeRuralOutlines(JurisdictionMap.Area limits)
        {
            outlinedLimits=limits;
            foreach(var site in ruralViews.Values)IncludeRuralOutline(site);
        }

        void IncludeRuralOutline(RuralView site)
        {
            var property=site.Property;
            if(outlinedLimits==null||outlinedRural.Contains(property.id))return;
            foreach(var home in property.homes)
            {
                if(!outlinedLimits.Contains(home.Point)||map.Jurisdictions.CityAt(home.Point)?.Id!=outlinedLimits.Id)continue;
                outlinedRural.Add(property.id);
                AddOutline(site.Claims[0]);
                break;
            }
        }

        double RuralDistance(RuralProperty property)
        {
            double distance=double.PositiveInfinity;
            foreach(var home in property.homes)
                distance=Math.Min(distance,Math.Max(Math.Abs(home.x-ruralFocus.X),Math.Abs(home.z-ruralFocus.Z)));
            return distance;
        }

        void SyncRural(MapPoint focus,float range,bool moved)
        {
            // Don't instantiate a region's worth of LOD groups on load. Keep a
            // margin outside the camera and admit one property per frame.
            double radius=range>15000?0:Math.Min(30000,range*2+2000);
            if(ruralRadius<0||Math.Abs(radius-ruralRadius)>ruralRadius*.1||
                Math.Abs(focus.X-ruralFocus.X)>350||Math.Abs(focus.Z-ruralFocus.Z)>350)
            {
                ruralFocus=focus;
                ruralRadius=radius;
                nearbyRural.Clear();distantRural.Clear();
                foreach(var (key,view) in ruralViews)
                    if(RuralDistance(view.Property)>=radius)distantRural.Add(key);
                foreach(int key in distantRural)
                {
                    var node=ruralViews[key].Root;
                    node.gameObject.SetActive(false);
                    Object.Destroy(node.gameObject);
                    if(meshes.Remove((key,0),out var entry)&&entry.Filter)Object.Destroy(entry.Filter.sharedMesh);
                    dirty.Remove((key,0));
                    ruralViews.Remove(key);
                }
                var sites=map.Towns.RuralProperties;
                if(radius>0)
                    for(int i=0;i<sites.Count;i++)
                        if(!ruralViews.ContainsKey(-sites[i].id)&&RuralDistance(sites[i])<radius)nearbyRural.Add(sites[i]);
                if(nearbyRural.Count>1)nearbyRural.Sort((a,b)=>RuralDistance(b).CompareTo(RuralDistance(a)));
            }
            if(moved)
                foreach(var view in ruralViews.Values)view.Root.localPosition=view.Center.RelativeTo(origin);
            if(nearbyRural.Count==0)return;
            var property=nearbyRural[^1];
            nearbyRural.RemoveAt(nearbyRural.Count-1);
            var site=new RuralView
            {
                Property=property,
                Claims=new TownSimulation.Claim[property.homes.Length],
                Root=new GameObject("Rural property "+property.id).transform
            };
            site.Root.SetParent(root,false);
            site.Root.localPosition=site.Center.RelativeTo(origin);
            ruralViews.Add(-property.id,site);
            for(int i=0;i<property.homes.Length;i++)
            {
                site.Claims[i]=new TownSimulation.Claim(property.homes[i],property);
                QueueHome(-property.id,i);
            }
            IncludeRuralOutline(site);
        }

        void ClearRural()
        {
            ruralRadius=-1;
            foreach(var site in ruralViews.Values)
            {
                site.Root.gameObject.SetActive(false);
                Object.Destroy(site.Root.gameObject);
            }
            ruralViews.Clear();
            nearbyRural.Clear();
        }
    }
}

using System.Collections.Generic;
using UnityEngine;
using Zone=ProjectCounty.Foundation.PropertyCatalog.Zone;

namespace ProjectCounty.Foundation
{
    internal sealed partial class PropertyDetails
    {
        Rect poolArea;
        Vector3 waterCenter;
        bool raisedPool;
        // Decorative only. Keep the same season for a whole play session, including
        // when a terrain edit causes a single mesh to be regenerated.
        static readonly Zone season=System.DateTime.UtcNow.Month switch
        {
            3 or 4 or 5=>Zone.spring,6 or 7 or 8=>Zone.summer,9 or 10 or 11=>Zone.autumn,_=>Zone.winter
        };

        void AddCatalogProps(bool duplex,bool flatRoof,bool workshop,List<Vector3> vertices,List<Color> colors,List<int> indices)
        {
            // Independent seed ranges keep the other yard features stable when a prop doesn't fit.
            var catalog=PropertyCatalog.Current;
            bool shared=flatRoof||duplex;
            int start=vertices.Count;
            int placed=0;
            var chosen=new List<PropertyCatalog.Model>(6);
            if(poolArea.width>0)
            {
                Choose(Zone.pool,300);
                if(Roll(310)<.7f)
                {
                    bool rim=!raisedPool&&Roll(311)<.36f;
                    var options=catalog.In(rim?Zone.rim:Zone.water);
                    var item=options[Pick(312,options.Count)];
                    float z=rim?poolArea.yMin+item.Size.z*.5f+.33f:waterCenter.z+.45f;
                    float y=waterCenter.y-(rim?.095f:.046f);
                    Emit(item,waterCenter.x,y,z,vertices,colors,indices,true);
                    placed++;
                }
            }
            if(farm)
            {
                Choose(Zone.farm,400);
                Choose(Zone.farm,500);
                if(Roll(601)<.7f)Choose(Roll(602)<.18f?Zone.trade:Zone.farm,600);
            }
            else
            {
                if(shared)Choose(Zone.shared,400);
                if(Roll(501)<(workshop?.6f:.22f))Choose(workshop&&Roll(502)<.3f?Zone.trade:Zone.drive,500);
                if(Roll(601)<.32f)Choose(Zone.large,600);
            }
            if(Roll(701)<.72f)Choose(Roll(702)<.14f?season:Zone.front,700);
            Choose(Roll(801)<.56f?Zone.garden:Zone.rear,800);
            if(!farm||placed<3)Choose(Roll(901)<.45f?Zone.patio:Zone.side,900);
            if(placed<3||Roll(1001)<.28f)Choose(shared?Zone.shared:Zone.side,1000);
            if(placed<2)Choose(Zone.garden,1100);

            void Choose(Zone zone,int key)
            {
                // Bound both mesh growth and placement work on congested parcels.
                if(placed>=5||vertices.Count-start>=900)return;
                var options=catalog.In(zone);
                if(options.Count==0)return;
                int first=Pick(key,options.Count);
                for(int attempt=0;attempt<3;attempt++)
                {
                    var model=options[(first+attempt)%options.Count];
                    if(chosen.Contains(model))continue;
                    float w=model.Size.x+.4f,d=model.Size.z+.4f;
                    float tolerance=Mathf.Clamp(model.Size.y*.22f,.07f,.55f);
                    int sign=Roll(key+2)<.5f?side:-side;
                    for(int spot=0;spot<6;spot++)
                    {
                        int s=(spot&1)==0?sign:-sign;
                        float jitter=Roll(key+3+spot/2);
                        float x,z;
                        switch(zone)
                        {
                            case Zone.spring:case Zone.summer:case Zone.autumn:case Zone.winter:
                            case Zone.front:
                                x=s*((duplex?2.3f:1.55f)+w*.5f+jitter*width);
                                z=depth+.39f+d*.5f+spot/2*.62f;
                                break;
                            case Zone.pool:
                                x=poolArea.center.x+s*(poolArea.width+w)*.5f;
                                z=poolArea.center.y+(spot/2-1)*poolArea.height*.32f;
                                break;
                            case Zone.trade:
                            case Zone.drive:
                            case Zone.side:
                                x=s*(width+w*.5f+.44f+spot/2*2.1f);
                                z=(depth-d*.5f)*(jitter*2-1);
                                break;
                            case Zone.farm:
                                x=s*(width+w*.5f+.54f+spot/2*1.15f);
                                z=(spot/2-1)*(9f-d*.5f)+jitter-.5f;
                                break;
                            default:
                                x=s*(spot<2?width*jitter:width+w*.5f+.5f+jitter*2);
                                z=-depth-d*.5f-.52f-(spot>=4?7:0)-jitter*2;
                                break;
                        }
                        if(!Reserve(x,z,w,d,tolerance,out float y))continue;
                        if(zone==Zone.drive||zone==Zone.trade)
                            Surface(x-w*.5f,x+w*.5f,z-d*.5f,z+d*.5f,Paving*.82f,.035f);
                        chosen.Add(model);
                        placed++;
                        Emit(model,x,y,z,vertices,colors,indices);
                        return;
                    }
                }
            }
        }

        void Emit(PropertyCatalog.Model model,float x,float y,float z,List<Vector3> vertices,List<Color> colors,List<int> indices,bool level=false)
        {
            // Interpolate terrain at the feet, blending to a level top. Four height
            // lookups per instance keep mesh rebuild cost independent of part count.
            var mesh=model.Geometry;
            int first=vertices.Count;
            float width=model.Size.x,depth=model.Size.z;
            float l=x-width*.5f,r=x+width*.5f,b=z-depth*.5f,f=z+depth*.5f;
            float lb=level?y:Ground(l,b),rb=level?y:Ground(r,b),lf=level?y:Ground(l,f),rf=level?y:Ground(r,f);
            float lift=model.Location is Zone.drive or Zone.trade?.035f:0;
            for(int i=0;i<mesh.Points.Length;i++)
            {
                Vector3 p=mesh.Points[i];
                float u=p.x/width+.5f,v=p.z/depth+.5f;
                float foot=Mathf.Lerp(Mathf.Lerp(lb,rb,u),Mathf.Lerp(lf,rf,u),v);
                float ground=Mathf.Lerp(foot,y,p.y/model.Size.y);
                vertices.Add(at(x+p.x,ground+p.y+lift,z+p.z));
                colors.Add(mesh.Tint(i,accent));
            }
            foreach(int index in mesh.Indices)indices.Add(first+index);
        }
    }
}

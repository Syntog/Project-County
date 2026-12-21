using UnityEngine;

namespace ProjectCounty.Foundation
{
    internal sealed partial class PropertyDetails
    {
        void Bins()
        {
            float x=side*(width+.81f),z=depth-1.1f;
            if(!Reserve(x,z,.89f,1.58f,.24f,out float y))return;
            for(int i=0;i<2;i++)
            {
                float center=z-.38f+i*.76f;
                Color color=i==0?Iron:new Color(.19f,.37f,.47f);
                Box(x,y-.18f,center,.6f,1.16f,.6f,color);
                Box(x,y+.98f,center,.7f,.12f,.7f,color*1.29f);
            }
        }

        void YardActivity()
        {
            int kind=Pick(200,3);
            for(int i=0;i<4;i++)
            {
                float x=side*(i%2==0?1:-1)*(width+2.95f),z=-depth-(i<2?3.3f:9);
                if(!Reserve(x,z,5.1f,4.7f,.37f,out float y))continue;
                if(kind==0)
                {
                    // Twin swings on a timber A-frame.
                    for(int s=-1;s<=1;s+=2)
                    {
                        float end=x+s*2;
                        for(int leg=-1;leg<=1;leg+=2)
                        {
                            float foot=z+leg*1.25f;
                            quad(at(end-.09f,y-.38f,foot),at(end+.09f,y-.38f,foot),
                                at(end+.09f,y+2.65f,z),at(end-.09f,y+2.65f,z),Timber);
                        }
                        float seat=x+s*.86f;
                        Box(seat,y+.46f,z,.88f,.13f,.44f,accent);
                        for(int rope=-1;rope<=1;rope+=2)Box(seat+rope*.37f,y+.59f,z,.042f,2.06f,.042f,Iron);
                    }
                    Box(x,y+2.58f,z,4.5f,.18f,.2f,Timber);
                }
                else if(kind==1)
                {
                    // Laundry line with staggered linens.
                    for(int s=-1;s<=1;s+=2)Box(x+s*2.1f,y-.4f,z,.14f,2.58f,.14f,Timber);
                    Box(x,y+2.04f,z,4.2f,.04f,.04f,Iron);
                    for(int j=0;j<4;j++)
                    {
                        float left=x-1.92f+j,low=y+.62f+Roll(201+j)*.8f;
                        quad(at(left,low,z+.28f),at(left+.84f,low,z+.28f),at(left+.84f,y+2.07f,z),
                            at(left,y+2.07f,z),j%2==0?Trim:accent);
                    }
                }
                else
                {
                    // Gravel sitting area with benches and a brick fire ring.
                    Surface(x-2.35f,x+2.35f,z-2.15f,z+2.15f,Paving*.77f,.06f);
                    for(int s=-1;s<=1;s+=2)
                    {
                        Box(x,y-.35f,z+s*1.53f,2.35f,.84f,.56f,Timber);
                        Box(x,y+.49f,z+s*1.8f,2.35f,.57f,.12f,Timber);
                        Box(x,y-.36f,z+s*.58f,1.4f,.79f,.24f,Brick);
                        Box(x+s*.58f,y-.36f,z,.24f,.79f,.92f,Brick);
                    }
                    Box(x,y-.36f,z,.92f,.62f,.92f,Iron);
                }
                return;
            }
        }

        void Awning(float half)
        {
            for(int i=0;i<7;i++)
            {
                float l=half*(2*i/7f-1),r=l+2*half/7;
                Color fabric=i%2==0?accent:Trim;
                var a=at(l,2.35f,depth+1.2f);var b=at(r,2.35f,depth+1.2f);
                quad(at(l,2.77f,depth),at(r,2.77f,depth),b,a,fabric);
                quad(a,b,b-Vector3.up*.15f,a-Vector3.up*.15f,fabric*.84f);
            }
        }

        void Patio()
        {
            float z=-depth-2.55f;
            if(!Reserve(0,z,6.2f,4.4f,.46f,out float y))return;
            bool wood=Roll(120)<.54f;
            Box(0,y-.52f,z,6,.68f,4.3f,wood?Timber:Paving);
            y+=.16f;
            if(wood)Boards(-2.96f,2.96f,y,z-2.1f,4.2f);
            Seating(-.68f,y,z);
            if(Roll(121)<.67f)
            {
                // Grill with a lid, side shelf and a narrow metal handle.
                Box(2,y,z,.92f,.8f,.64f,Iron);
                Box(2,y+.8f,z,1,.34f,.72f,Iron*.71f);
                Box(2,y+.93f,z+.38f,.65f,.06f,.08f,Trim);
                Box(2.64f,y+.77f,z,.38f,.08f,.58f,Iron);
            }
        }

        void Boards(float l,float r,float y,float start,float length)
        {
            for(int i=0;i<10;i++)
            {
                float z=start+length*i*.1f;
                quad(at(l,y+.018f,z),at(r,y+.018f,z),at(r,y+.018f,z+length*.096f),
                    at(l,y+.018f,z+length*.096f),Timber*(1.22f+.09f*(i%2)));
            }
        }

        void Seating(float x,float y,float z)
        {
            Box(x,y,z,.16f,.74f,.16f,Iron);
            Box(x,y+.74f,z,1.32f,.09f,1,Trim);
            for(int s=-1;s<=1;s+=2)
            {
                Box(x,y,z+s*1.02f,.67f,.44f,.62f,Timber);
                Box(x,y+.44f,z+s*1.02f,.68f,.1f,.64f,accent);
                Box(x,y+.43f,z+s*1.33f,.68f,.55f,.1f,Timber);
            }
            Box(x,y+.83f,z,.08f,1.93f,.08f,Trim);
            var top=at(x,y+2.78f,z);
            for(int i=0;i<8;i++)
                triangle(top,Rim(i),Rim(i+1),i%2==0?accent:Trim);
            Vector3 Rim(int i)=>at(x+1.45f*Mathf.Cos(i*Mathf.PI/4),y+2.3f,z+1.45f*Mathf.Sin(i*Mathf.PI/4));
        }

        void Pool(bool raised)
        {
            float d=raised?6.8f:9.2f,z=-depth-d*.5f-1.4f;
            for(int i=0;i<3;i++)
            {
                float x=i==0?0:(i==1?1:-1)*side*(width+5.8f);
                if(!Reserve(x,z,10.4f,d+.4f,raised?.58f:.30f,out float y))continue;
                poolArea=occupied[occupied.Count-1];
                Color water=new(.14f,.65f,.76f);
                float px=x-side*1.85f,deck=x+side*3.17f;
                waterCenter=new Vector3(px,y+(raised?1.29f:.218f),z);
                raisedPool=raised;
                if(raised)
                {
                    // Ribbed round pool with a raised timber platform and steps.
                    for(int j=0;j<16;j++)
                    {
                        quad(Ring(j,2.85f,-.6f),Ring(j+1,2.85f,-.6f),Ring(j+1,2.85f,1.36f),Ring(j,2.85f,1.36f),
                            j%2==0?Trim*.82f:Trim*.66f);
                        quad(Ring(j,2.91f,1.37f),Ring(j+1,2.91f,1.37f),Ring(j+1,2.67f,1.37f),Ring(j,2.67f,1.37f),Trim);
                        triangle(at(px,y+1.29f,z),Ring(j,2.85f,1.29f),Ring(j+1,2.85f,1.29f),water);
                    }
                    Vector3 Ring(int j,float r,float h)=>at(px+r*Mathf.Cos(j*Mathf.PI/8),y+h,z+r*Mathf.Sin(j*Mathf.PI/8));
                    Box(deck,y-.62f,z-.65f,3.66f,1.96f,5.2f,Timber);
                    Boards(deck-1.82f,deck+1.82f,y+1.34f,z-3.24f,5.16f);
                    for(int j=0;j<5;j++)
                        Box(deck,y-.6f,z+2.08f+j*.27f,1.64f,1.73f-j*.22f,.28f,Timber*1.2f);
                    Seating(deck,y+1.36f,z-.65f);
                }
                else
                {
                    Box(x,y-.34f,z,10,.46f,d,Paving);
                    Box(px,y+.12f,z,5.42f,.07f,8.2f,Trim);
                    Box(px,y+.19f,z,4.94f,.028f,7.72f,water);
                    for(int step=0;step<3;step++)
                        Box(px,y+.22f,z+3.6f-step*.4f,2.4f-step*.36f,.012f,.38f,water*(1.3f-step*.09f));
                    Seating(deck,y+.12f,z-1.48f);
                    for(int s=-1;s<=1;s+=2)
                    {
                        Box(deck+s*.75f,y+.12f,z+1.95f,.83f,.26f,2.18f,Trim);
                        Box(deck+s*.75f,y+.38f,z+1.95f,.75f,.09f,2.06f,accent);
                        Box(deck+s*.75f,y+.47f,z+2.76f,.73f,.12f,.38f,Trim);
                    }
                }
                return;
            }
        }

        // Shed, vehicle workshop and barn share a gable frame.
        void Building(float x,float y,float z,float w,float d,float h,int kind)
        {
            bool barn=kind==2,garage=kind==1;
            Color wall=barn?Brick:garage?Trim*.86f:accent;
            Color roof=Roll(126)<.5f?Iron:new Color(.35f,.41f,.38f);
            float b=z-d*.5f,f=z+d*.5f,l=x-w*.5f,r=x+w*.5f,t=y+h,ridge=t+w*(barn?.36f:.24f);
            Box(x,y-.85f,z,w,h+.85f,d,wall);
            triangle(at(l,t,f),at(r,t,f),at(x,ridge,f),wall);
            triangle(at(l,t,b),at(r,t,b),at(x,ridge,b),wall*.82f);
            for(int s=-1;s<=1;s+=2)
            {
                float edge=x+s*(w*.5f+.22f);
                quad(at(edge,t-.10f,b-.2f),at(edge,t-.10f,f+.2f),at(x,ridge,f+.2f),at(x,ridge,b-.2f),s==1?roof:roof*.77f);
                float sx=x+s*(w*.5f+.035f);
                quad(at(sx,t-1.48f,z-.75f),at(sx,t-1.48f,z+.75f),at(sx,t-.55f,z+.75f),at(sx,t-.55f,z-.75f),Iron);
            }
            float door=garage?4.3f:barn?3.7f:1.62f;
            Box(x,y-.24f,f+.055f,door,h-.16f,.11f,garage?Iron:Timber);
            Box(x,t-.42f,f+.12f,door+.3f,.16f,.14f,Trim);
            if(garage)
            {
                for(int i=1;i<=5;i++)
                    Box(x,y+i*.46f,f+.13f,door,.055f,.035f,Trim*.68f);
            }
            else
            {
                Box(x,y-.1f,f+.15f,.11f,h-.32f,.08f,Trim);
                if(barn)
                {
                    Box(x,t+.18f,f+.06f,1.16f,1.16f,.12f,Iron);
                    for(int s=-1;s<=1;s+=2)
                        quad(at(x,y,f+.21f),at(x+s*.16f,y,f+.21f),at(x+s*1.85f,t-.55f,f+.21f),at(x+s*1.69f,t-.55f,f+.21f),Trim);
                }
            }
        }

        void Vehicle(float x,float z,bool pickup)
        {
            float front=Ground(x,z+1.5f),back=Ground(x,z-1.5f);
            if(Mathf.Abs(front-back)>.52f)return;
            float y=(front+back)*.5f+.07f;
            Color paint=Pick(127,4) switch {0=>Iron,1=>Trim,2=>Brick,_=>accent};
            Box(x,y+.26f,z,1.87f,.63f,4.65f,paint);
            float cab=z+(pickup?.52f:-.12f);
            Box(x,y+.89f,cab,1.65f,.57f,pickup?1.62f:2.52f,new Color(.15f,.23f,.29f));
            Box(x,y+1.46f,cab,1.73f,.11f,pickup?1.7f:2.6f,paint);
            if(pickup)Box(x,y+.89f,z-1.28f,1.54f,.04f,1.76f,Iron);
            for(int s=-1;s<=1;s+=2)
            {
                Box(x+s*.65f,y+.56f,z+2.34f,.43f,.19f,.06f,Trim);
                Box(x+s*.65f,y+.56f,z-2.34f,.34f,.2f,.06f,Brick);
                for(int axle=-1;axle<=1;axle+=2)
                {
                    float wheel=z+axle*1.5f;
                    Box(x+s*.87f,Ground(x,wheel)+.06f,wheel,.28f,.58f,.65f,Iron*.48f);
                }
            }
        }

        // Opaque A07 and C06 share the existing property mesh. Copy the eight
        // source buffers once, including their linear vertex colors. The yard
        // shader is unlit, so bake a little crown relief into these colors.
        sealed class YardPlant
        {
            public readonly Vector3[] Points;
            public readonly Color[] Colors;
            public readonly int[] Indices;
            public readonly float Radius;

            public YardPlant(string family,int form)
            {
                var mesh=Resources.Load<Mesh>($"CountyForest/MC_{family}_{form+1:D2}_LOD2");
                Points=mesh.vertices;
                Colors=mesh.colors;
                Indices=mesh.triangles;
                var normals=mesh.normals;
                bool gamma=QualitySettings.activeColorSpace==ColorSpace.Gamma;
                for(int i=0;i<Points.Length;i++)
                {
                    var p=Points[i];
                    Radius=Mathf.Max(Radius,Mathf.Sqrt(p.x*p.x+p.z*p.z));
                    Color c=Colors[i]*(.84f+.28f*normals[i].y);
                    Colors[i]=gamma?c.gamma:c;
                }
            }
        }
        static readonly YardPlant[] yardPlants=new YardPlant[8];

        void Plant(float x,float y,float z,float radius,int key,bool tree)
        {
            int form=ForestHabitat.Form(seed,key,tree?0:1);
            int model=(tree?24:84)+form;
            var plant=yardPlants[(tree?0:4)+form]??=new YardPlant(tree?"A07":"C06",form);
            uint id=unchecked(seed+(uint)(key+(tree?140:80))*0x9e3779b9u);
            var turn=Quaternion.Euler(0,ForestHabitat.Yaw(model,id),0);
            var scale=ForestHabitat.Scale(model,id);
            // Fit the actual crown about its root, including asymmetric limbs.
            // The radius bound holds at every turn inside the original reserve.
            scale.x=scale.z=Mathf.Min(scale.x,radius/plant.Radius);
            scale.y=Mathf.Min(scale.y,scale.x*1.22f);
            float tone=Roll((tree?155:110)+key);
            Color tint=new(.87f+.22f*tone,.94f+.10f*tone,1.05f-.23f*tone);
            int first=plantingBatch.vertices.Count;
            y-=tree?.09f:.045f;
            for(int i=0;i<plant.Points.Length;i++)
            {
                var p=turn*Vector3.Scale(plant.Points[i],scale);
                plantingBatch.vertices.Add(at(x+p.x,y+p.y,z+p.z));
                Color color=plant.Colors[i]*tint;
                color.a=1;
                plantingBatch.colors.Add(color);
            }
            foreach(int index in plant.Indices)plantingBatch.indices.Add(first+index);
        }
    }
}

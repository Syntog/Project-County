using System;
using UnityEngine;
using static ProjectCounty.Foundation.FarmPlotGeometry;

namespace ProjectCounty.Foundation
{
    // A stand is a function of the original survey, never of a camera or tile.
    // The caller handles access, land use and clearing at the actual root.
    public readonly struct ForestHabitat
    {
        // Terrain Models library order, four distinct forms per family.
        enum Family
        {
            Oak,Maple,Aspen,Birch,Cottonwood,Willow,Yard,Apple,
            Pine,Spruce,Fir,Cedar,CoastalPine,Palm,Tropical,Cypress,
            HardwoodSapling,ConiferSapling,Dogwood,Juniper,Scrub,Garden,Fern,Understory,
            Snag,Windthrow,Stump,CutStump,Log,NurseLog,Brush,Driftwood
        }
        enum Stand { Open,Hardwoods,Pines,Uplands,Ridge,Dry,Creek,Bottomland,Coast,Beach,Island }

        public readonly float Density,Understory;
        readonly Stand stand;
        readonly int form;
        readonly bool planted,steep,shore;

        ForestHabitat(float density,float understory,Stand stand,int form,bool planted,bool steep,bool shore)
        {
            Density=density;Understory=understory;this.stand=stand;this.form=form;
            this.planted=planted;this.steep=steep;this.shore=shore;
        }

        static float Smooth(float t)=>t*t*(3-2*t);
        static float Rise(float a,float b,float x)=>Smooth(Math.Clamp((x-a)/(b-a),0,1));

        // Value noise sampled in world metres. Shear the two axes so grove
        // edges do not line up with the survey grid or planted rows.
        static float Patch(uint key,double x,double z,double span)
        {
            double a=(x+.37*z)/span,b=(z+.19*x)/span;
            int i=(int)Math.Floor(a),j=(int)Math.Floor(b);
            float u=Smooth((float)(a-i)),v=Smooth((float)(b-j));
            unchecked
            {
                const uint east=0x9e3779b9u,north=0x85ebca6bu;
                uint k=key+east*(uint)i+north*(uint)j;
                return (Roll(k)*(1-u)+Roll(k+east)*u)*(1-v)+
                    (Roll(k+north)*(1-u)+Roll(k+north+east)*u)*v;
            }
        }

        // Woodland already includes variation at 465 and 139 m. A third
        // scale breaks up the fringe and opens occasional gaps in deep woods.
        public static float Coverage(uint key,double x,double z,float forest)
        {
            float local=Patch(key^0xa92c674du,x,z,57);
            return Rise(.16f,.70f,forest+.49f*(local-.5f))*Rise(.035f,.225f,local);
        }

        // Alternate pairs along both axes, then vary the form within each
        // pair. Cardinal neighbors never repeat an identical silhouette.
        public static int Form(uint key,int sx,int sz)
        {
            uint cell=unchecked(key+(uint)sx*374761393u+(uint)sz*668265263u);
            return ((sx^sz^(int)(key&1))&1)+(Roll(cell)<.5f?0:2);
        }

        public static ForestHabitat Sample(uint key,double x,double z,float forest,float height,
            Vector3 normal,Vector4 cover,bool islands,bool planted=false)
        {
            float woods=planted?.94f:Coverage(key,x,z,forest);
            float patch=Patch(key^0x21cd3b5fu,x,z,181);
            float slope=1-normal.y; // 0.034 at 15 degrees, 0.101 at 26
            bool steep=slope>.034f;
            float sun=Math.Clamp(.5f+1.7f*(normal.z*.5f-normal.x*.86f),0,1);
            float wet=Rise(.30f,.78f,cover.x);
            float dry=Rise(.36f,.81f,cover.y+.15f*(sun-.5f));
            float high=height+330*(patch-.5f)+165*(.5f-sun);
            float bank=Rise(.025f,.24f,cover.w);
            float soil=(1-(islands?Rise(.014f,.034f,slope):Rise(.029f,.101f,slope)))*(1-.84f*cover.z);
            float timber=1-Rise(1870,2730,high);
            // Sheltered draws carry ribbons of trees across open country.
            // Leave the loose centre of a bar open. Scrub extends upslope
            // beyond the tree line and out into dry grassland.
            float rooted=woods+(1-woods)*wet*(.34f+.32f*bank);
            float trees=rooted*soil*timber*(1-.93f*cover.w)*(1-(planted?.13f:.72f)*dry);
            float shrubs=(planted?.16f:.39f*rooted+.27f*dry+.18f*wet+.11f*bank)*
                soil*(1-Rise(2540,3220,high));

            Stand stand;
            if(islands)stand=height<12+42*patch?Stand.Beach:Stand.Island;
            else if(steep)stand=high>850?Stand.Ridge:Stand.Dry;
            else if(height<6+17*patch)stand=Stand.Coast;
            else if(high>1480)stand=Stand.Ridge;
            else if(high>840)stand=Stand.Uplands;
            else if(bank>.1f||wet>.69f)stand=bank>.25f&&high<460?Stand.Bottomland:Stand.Creek;
            else if(dry>.46f)stand=Stand.Dry;
            else if(patch>.68f+.15f*(sun-.5f))stand=Stand.Pines;
            else stand=woods<.36f?Stand.Open:Stand.Hardwoods;
            int form=Form(key,(int)(x/TerrainMap.Spacing),(int)(z/TerrainMap.Spacing));
            return new ForestHabitat(trees,shrubs,stand,form,planted,steep,bank>.1f||height<5);
        }

        public int Tree(uint seed)
        {
            float r=Roll(seed^0xd3e21509u);
            Family tree=stand switch
            {
                Stand.Beach=>r<.82f?Family.Palm:Family.Tropical,
                Stand.Island=>r<.91f?Family.Tropical:Family.Palm,
                Stand.Coast=>r<.76f?Family.CoastalPine:Family.Pine,
                Stand.Bottomland=>r<.43f?Family.Cypress:r<.71f?Family.Willow:Family.Cottonwood,
                Stand.Creek=>r<.52f?Family.Birch:r<.83f?Family.Cottonwood:Family.Willow,
                Stand.Ridge=>steep||r<.73f?Family.Fir:Family.Spruce,
                Stand.Uplands=>r<.43f?Family.Spruce:r<.77f?Family.Aspen:Family.Fir,
                Stand.Dry=>steep||r<.70f?Family.Cedar:Family.Oak,
                Stand.Pines=>r<.69f?Family.Pine:r<.89f?Family.Spruce:Family.Maple,
                Stand.Hardwoods=>r<.53f?Family.Maple:r<.86f?Family.Oak:Family.Pine,
                _=>r<.80f?Family.Oak:Family.Maple
            };
            return 4*(int)tree+form;
        }

        public int Shrub(uint seed)
        {
            float r=Roll(seed^0x7102c8e5u);
            Family plant;
            if(steep)plant=r<.09f?Family.Snag:Family.Juniper;
            else if(planted&&r<.09f)plant=Family.CutStump;
            else if(stand==Stand.Coast||stand==Stand.Beach)
                plant=shore&&r<.28f?Family.Driftwood:stand==Stand.Coast?Family.ConiferSapling:Family.Understory;
            else if(stand==Stand.Bottomland||stand==Stand.Creek)
                plant=r<.05f?Family.Windthrow:shore&&r<.16f?Family.Brush:Family.Dogwood;
            else if(stand==Stand.Dry||stand==Stand.Open)plant=r<.75f?Family.Scrub:Family.Juniper;
            else if(r<.12f)plant=r<.03f?Family.Snag:r<.06f?Family.Stump:r<.09f?Family.Log:Family.NurseLog;
            else if(stand==Stand.Island)plant=Family.Understory;
            else if(stand==Stand.Ridge)plant=r<.66f?Family.Juniper:Family.ConiferSapling;
            else if(r<.53f)plant=Family.Fern;
            else plant=stand==Stand.Hardwoods?Family.HardwoodSapling:Family.ConiferSapling;
            return 4*(int)plant+form;
        }

        public static float Yaw(int model,uint seed)
        {
            float turn=Roll(seed^0x08420efbu);
            // Coastal pine and palm were authored with the wind toward -X.
            var family=(Family)(model/4);
            return family==Family.CoastalPine||family==Family.Palm?(330+60*turn)%360:360*turn;
        }

        public static Vector3 Scale(int model,uint seed)
        {
            var (min,max)=limits[model];
            float age=Roll(seed^0x192bfa94u);
            float height=min+(max-min)*age;
            float width=min+(max-min)*(.56f*age+.44f*Roll(seed^0xbc1531e7u));
            return new Vector3(width,height,width);
        }

        // Terrain Models/Placement.json testedUniformScale, rounded inward.
        // Keep both height and spread inside each form's authored envelope.
        static readonly (float min,float max)[] limits={
            (.880f,1.120f),(.915f,1.032f),(.880f,1.120f),(.880f,1.007f), // A01
            (.880f,1.120f),(.880f,1.120f),(.926f,1.042f),(.880f,1.023f), // A02
            (.880f,1.120f),(.880f,1.015f),(.919f,1.120f),(.880f,1.120f), // A03
            (.880f,1.120f),(.880f,1.120f),(.899f,1.021f),(.918f,1.020f), // A04
            (.880f,1.020f),(.880f,1.024f),(.880f,1.120f),(.914f,1.067f), // A05
            (.880f,1.120f),(.904f,1.120f),(.880f,1.003f),(.880f,1.030f), // A06
            (.950f,1.050f),(.957f,1.050f),(.950f,1.048f),(.950f,1.050f), // A07
            (.950f,1.050f),(.983f,1.050f),(.950f,1.018f),(.950f,1.011f), // A08
            (.880f,1.026f),(.880f,1.120f),(.944f,1.120f),(.880f,1.062f), // B01
            (.880f,1.120f),(.880f,1.040f),(.922f,1.038f),(.880f,1.120f), // B02
            (.928f,1.120f),(.880f,1.025f),(.880f,1.120f),(.880f,1.120f), // B03
            (.905f,1.120f),(.880f,1.052f),(.880f,1.120f),(.880f,1.025f), // B04
            (.880f,1.120f),(.880f,1.100f),(.880f,1.083f),(.880f,1.120f), // B05
            (.914f,1.120f),(.880f,1.034f),(.904f,1.120f),(.880f,1.120f), // B06
            (.880f,1.038f),(.880f,1.021f),(.880f,1.120f),(.893f,1.120f), // B07
            (.880f,1.120f),(.880f,1.026f),(.928f,1.120f),(.880f,1.028f), // B08
            (.880f,1.120f),(.880f,1.047f),(.880f,1.120f),(.880f,1.034f), // C01
            (.880f,1.120f),(.880f,1.019f),(.880f,1.120f),(.880f,1.018f), // C02
            (.900f,1.100f),(.900f,1.100f),(.900f,1.035f),(.900f,1.100f), // C03
            (.900f,1.100f),(.900f,1.025f),(.900f,1.086f),(.900f,1.100f), // C04
            (.900f,1.100f),(.900f,1.089f),(.900f,1.050f),(.900f,1.100f), // C05
            (.950f,1.046f),(.950f,1.050f),(.950f,1.024f),(.950f,1.012f), // C06
            (.900f,1.100f),(.900f,1.100f),(.900f,1.100f),(.900f,1.006f), // C07
            (.900f,1.037f),(.900f,1.100f),(.900f,1.010f),(.900f,1.100f), // C08
            (.900f,1.100f),(.900f,1.041f),(.900f,1.100f),(.900f,1.100f), // D01
            (.900f,1.067f),(.900f,1.100f),(.900f,1.100f),(.900f,1.100f), // D02
            (.900f,1.100f),(.900f,1.100f),(.900f,1.034f),(.900f,1.100f), // D03
            (.950f,1.050f),(.950f,1.050f),(.950f,1.050f),(.950f,1.050f), // D04
            (.900f,1.100f),(.900f,1.100f),(.900f,1.100f),(.900f,1.081f), // D05
            (.900f,1.100f),(.900f,1.100f),(.900f,1.100f),(.900f,1.073f), // D06
            (.900f,1.100f),(.900f,1.100f),(.900f,1.100f),(.900f,1.029f), // D07
            (.900f,1.100f),(.900f,1.100f),(.900f,1.100f),(.900f,1.100f), // D08
        };
    }
}

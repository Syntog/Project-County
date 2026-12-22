StructuredBuffer<int2> _Cells;
StructuredBuffer<int> _Members;
StructuredBuffer<float4> _Cities;
StructuredBuffer<float2> _Vertices;
StructuredBuffer<int3> _PhaseRanges;
StructuredBuffer<float> _PhaseValues;
float4 _PhaseShape;
float2 _PhaseCore;
int _GridSize;

float3 CityPhaseTint(float3 ground,float2 position,float footprint)
{
    if(any(position<0)||any(position>_MapExtent))return ground;
    int2 cell=min((int2)(position*(_GridSize/_MapExtent)),_GridSize-1);
    int2 range=_Cells[cell.y*_GridSize+cell.x];
    [loop] for(int n=0;n<range.y;n++)
    {
        int index=_Members[range.x+n];
        int city=3*index;
        float4 bounds=_Cities[city];
        if(any(position<bounds.xy)||any(position>bounds.zw))continue;
        float3 center=_Cities[city+1].xyz;
        float2 p=position-center.xy;
        int2 ring=(int2)_Cities[city+2].xy;
        bool inside=false;
        float dist2=1e30;
        float2 a=_Vertices[ring.x];
        [loop] for(int i=1;i<=ring.y;i++)
        {
            float2 b=_Vertices[ring.x+i],edge=b-a,ap=p-a;
            float2 diff=ap-edge*saturate(dot(ap,edge)/max(dot(edge,edge),1e-10));
            dist2=min(dist2,dot(diff,diff));
            if((a.y>p.y)!=(b.y>p.y))
                if(p.x<a.x+edge.x*(p.y-a.y)/edge.y)inside=!inside;
            a=b;
        }
        if(!inside)continue;
        // Match JurisdictionMap.Area.SettlementPhase at every zoom level.
        float radius=length(p);
        float angle=radius>0?atan2(p.y,p.x):0;
        float reach=1+_PhaseShape.x*sin(2*angle+center.z)+_PhaseShape.y*sin(3*angle-center.z);
        float border=sqrt(dist2);
        float phase=radius/max(.0001,radius+border*reach);
        float inner=saturate(1-phase/_PhaseShape.w);
        float ramp=smoothstep(_PhaseCore.x,_PhaseCore.y,phase);
        phase*=1+_PhaseShape.z*ramp*inner*inner;
        // Bilinear lookup of the exact immutable grid used by PhaseField.Sample.
        int3 grid=_PhaseRanges[index];
        if(grid.y>0)
        {
            float2 uv=saturate((position-bounds.xy)/max(bounds.zw-bounds.xy,.001))*(grid.yz-1);
            int2 ij=min((int2)uv,grid.yz-2);
            float2 t=uv-ij;
            int k=grid.x+ij.y*grid.y+ij.x;
            float lower=lerp(_PhaseValues[k],_PhaseValues[k+1],t.x);
            float upper=lerp(_PhaseValues[k+grid.y],_PhaseValues[k+grid.y+1],t.x);
            phase/=1+lerp(lower,upper,t.y);
        }
        // Antialias the inner edge without extending the tint outside the city.
        float coverage=smoothstep(0,max(.025,footprint),border);
        return lerp(ground,SurveyTint(phase),.5*coverage);
    }
    return ground;
}

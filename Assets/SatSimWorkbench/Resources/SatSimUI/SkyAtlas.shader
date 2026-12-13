Shader "Hidden/SatSim/SkyAtlas" {
SubShader {
    Cull Off ZWrite Off ZTest Always
    CGINCLUDE
    #include "UnityCG.cginc"
    float3 _Right, _Up, _Aim;
    float4 _View;  // tangent-plane half extents and pixels
    float4 _Frame; // half extents and roll
    float _Limit, _Galaxy, _Intensity, _Radius, _Bloom, _Saturation;
    struct Out { float4 pos:SV_POSITION; float2 p:TEXCOORD0; float4 star:TEXCOORD1; };
    ENDCG
    Pass {
        CGPROGRAM
        #pragma target 4.5
        #pragma vertex vertex
        #pragma fragment pixel
        sampler2D _MilkyWay;
        Out vertex(uint i:SV_VertexID) {
            Out o;
            o.p=float2((i<<1)&2,i&2)*2-1;
            o.pos=float4(o.p,0,1); o.star=0;
            o.pos.y=-o.pos.y;
            return o;
        }
        float4 pixel(Out i):SV_Target {
            float2 t=i.p*_View.xy;
            float3 d=normalize(_Aim+t.x*_Right+t.y*_Up);
            float2 uv=float2(atan2(d.x,d.y)/6.28318530718,0.5+asin(clamp(d.z,-1,1))/3.14159265);
            float3 sky=tex2Dlod(_MilkyWay,float4(uv,0,0)).rgb;
            float3 rgb=float3(.014,.025,.050)+sky*float3(.92,1.02,1.16)*_Galaxy;
            float2 local=float2(dot(t,_Frame.zw),dot(t,float2(-_Frame.w,_Frame.z)));
            float2 box=(abs(local)-_Frame.xy)*_View.w/(2*_View.y);
            float edge=max(box.x,box.y);
            float2 p=abs(i.p)*_View.zw*.5;
            float crosshair=(1-smoothstep(.2,1.15,min(p.x,p.y)))*step(6,max(p.x,p.y))*step(max(p.x,p.y),14);
            float frameLine=1-smoothstep(.15,1.1,abs(edge));
            if (_Frame.x<=0) frameLine=0;
            rgb=lerp(rgb,float3(.36,.93,.82),max(frameLine*.80,crosshair*.9));
            #ifndef UNITY_COLORSPACE_GAMMA
            rgb=GammaToLinearSpace(rgb);
            #endif
            return float4(rgb,1);
        }
        ENDCG
    }
    Pass {
        Blend One One
        CGPROGRAM
        #pragma target 4.5
        #pragma vertex vertex
        #pragma fragment pixel
        struct Star { float3 d; float mag; float bv; };
        StructuredBuffer<Star> _Catalog;
        Out vertex(uint i:SV_VertexID, uint id:SV_InstanceID) {
            Star s=_Catalog[id];
            Out o=(Out)0;
            float z=dot(s.d,_Aim);
            if (s.mag>_Limit || z<=0) {o.pos=float4(-3,0,0,1);return o;}
            float2 p=float2(dot(s.d,_Right),dot(s.d,_Up))/(z*_View.xy);
            if (any(abs(p)>1.1)) {o.pos=float4(-3,0,0,1);return o;}
            float b=_Limit-s.mag;
            float power=min(4,.15*exp2(b*.64))*_Intensity;
            float size=.38+min(1.55,.068*b+.012*max(0,b-3)*b);
            float2 corner=float2(i==1||i==2||i==4,i==2||i==4||i==5)*2-1;
            o.p=corner*(b>3.4 ? 9 : 3);
            o.pos=float4(p+o.p*size*_Radius*2/_View.zw,0,1);
            float3 color=lerp(float3(.64,.78,1),float3(1,.96,.9),saturate(s.bv+.25));
            color=lerp(color,float3(1,.57,.29),saturate((s.bv-.74)*.92));
            o.star=float4(lerp(float3(1,1,1),color,_Saturation),power);
            o.pos.y=-o.pos.y;
            return o;
        }
        float4 pixel(Out i):SV_Target {
            float r2=dot(i.p,i.p);
            float halo=(.08*exp2(-.12*r2)+.018*exp2(-.034*r2))*saturate(i.star.a-.55);
            float3 rgb=i.star.rgb*i.star.a*(exp2(-.78*r2)+halo*_Bloom);
            #ifndef UNITY_COLORSPACE_GAMMA
            rgb=GammaToLinearSpace(rgb);
            #endif
            return float4(rgb,0);
        }
        ENDCG
    }
}
}

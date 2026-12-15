// The whole village is one ordered, premultiplied instanced draw. Each quad
// bounds one analytic path or texture layer. Work in unrotated LCD pixels.
struct Fragment {
    float4 pos : SV_Position;
    nointerpolation float4 x : TEXCOORD0;
    nointerpolation float4 y : TEXCOORD1;
    nointerpolation float4 p : TEXCOORD2;
    nointerpolation float4 rgba : TEXCOORD3;
    nointerpolation float4 light : TEXCOORD4;
    nointerpolation float4 clipX : TEXCOORD5;
    nointerpolation float4 clipY : TEXCOORD6;
};
Buffer<float4> instances : register(t0);
Fragment vs(uint corner:SV_VertexID, uint id:SV_InstanceID) {
    Fragment o;
    uint i=id*8;
    float4 bounds=instances[i];
    float2 xy=lerp(bounds.xy,bounds.zw,float2(corner&1,corner>>1));
    o.pos=float4(xy*float2(1,-1)/240+float2(-1,1),0,1);
    o.x=instances[i+1]; o.y=instances[i+2]; o.p=instances[i+3];
    o.rgba=instances[i+4]; o.light=instances[i+5];
    o.clipX=instances[i+6]; o.clipY=instances[i+7];
    return o;
}
Buffer<float2> points : register(t1);
Texture2D<float4> sky : register(t2);
Texture2D<float4> shore : register(t3);
Texture2D<float4> roofs : register(t4);
Texture2D<float4> hud : register(t5);
float seg2(float2 a,float2 b,float2 p) {
    float2 v=b-a, d=p-a;
    d-=v*saturate(dot(d,v)/max(1e-10,dot(v,v)));
    return dot(d,d);
}
float polygon(float2 p,int offset,int n,bool fill) {
    float2 a=points[offset+(fill?n-1:0)];
    float d=1e20;
    bool inside=false;
    [loop] for(int j=fill?0:1;j<n;++j) {
        float2 b=points[offset+j];
        d=min(d,seg2(a,b,p));
        if(fill && (a.y>p.y)!=(b.y>p.y)) {
            float side=(b.x-a.x)*(p.y-a.y)-(p.x-a.x)*(b.y-a.y);
            if((b.y>a.y)==(side>0))inside=!inside;
        }
        a=b;
    }
    return (inside?-1:1)*sqrt(d);
}
float4 ps(Fragment i) : SV_Target {
    float3 screen=float3(i.pos.xy,1);
    int kind=(int)i.x.w;
    float4 a=i.p;
    if(kind==6) {
        int3 coord=int3(i.pos.x,i.pos.y-a.y,0);
        if(a.x==0)return sky.Load(coord);
        if(a.x==1)return shore.Load(coord);
        if(a.x==2)return roofs.Load(coord);
        return hud.Load(coord);
    }
    float2 p=float2(dot(screen,i.x.xyz),dot(screen,i.y.xyz));
    float d;
    [branch] if(kind<=1) {
        float2 r=max(a.zw,0.0001);
        float2 unit=(p-a.xy)/r;
        float len=length(unit);
        d=(len-1)*len/max(0.00001,length(unit/r));
        if(len<0.0001)d=-min(r.x,r.y);
        if(kind==1)d=abs(d)-i.y.w;
    } else if(kind==2) {
        float2 q=abs(p-a.xy)-a.zw;
        d=max(q.x,q.y);
    } else if(kind==3){
        d=sqrt(seg2(a.xy,a.zw,p))-i.y.w;
    } else {
        d=polygon(p,(int)a.x,(int)a.y,kind==4);
        if(kind==5)d-=i.y.w;
    }
    float dx=length(i.x.xy),dy=length(i.y.xy);
    float aa=0.5*(dx+dy);
    float coverage=saturate(0.5-d/max(aa,0.00001));
    if(any(i.clipX.xy!=0)){
        float2 edge=1-abs(float2(dot(screen,i.clipX.xyz),dot(screen,i.clipY.xyz)));
        float2 c=saturate(.5+edge/max(float2(length(i.clipX.xy),length(i.clipY.xy)),1e-6));
        coverage*=c.x*c.y;
    }
    if(i.light.z>0){
        float f=saturate(length(p-i.light.xy)/i.light.z);
        i.rgba.rgb=lerp(i.rgba.rgb,float3(i.light.w,i.clipX.w,i.clipY.w),f);
        coverage*=1-f;
    }
    float alpha=coverage*i.rgba.a;
    return float4(i.rgba.rgb*alpha,alpha);
}

// Planet-space normals. One linear straight-alpha texture for the orbital globe.
cbuffer Parameters : register(b0) {
    uint Width, Height, Mode, Quality;
    float4 Args[64];
};
RWStructuredBuffer<uint> Pixels : register(u0);
float noise3(float3 p) {
    float3 a = floor(p), f = frac(p);
    f = f*f*(3-2*f);
    float n = dot(a,float3(1,31,113));
    float4 pos = n + float4(0,1,31,32);
    float4 q = lerp(frac(sin(pos)*7412.17), frac(sin(pos+113)*7412.17),f.z);
    return lerp(lerp(q.x,q.y,f.x),lerp(q.z,q.w,f.x),f.y);
}
[numthreads(8,8,1)]
void Shade(uint3 id:SV_DispatchThreadID) {
    if (id.x >= Width || id.y >= Height) return;
    float theta = 3.14159265 * (1.0 - (id.y + .5) / Height);
    float phi = 6.28318531 * (id.x + .5) / Width;
    float3 n = float3(sin(theta)*cos(phi),cos(theta),sin(theta)*sin(phi));
    float3 sun = Args[0].xyz, view = Args[1].xyz;
    float sunDot = dot(n,sun);
    float day = smoothstep(-.16,.61,sunDot)*Args[0].w;
    float shade = lerp(.57,.035,day);
    float cloud = 0;
    if (Args[2].x > 0 && day > .001) {
        float3 p = n*14 + float3(.021,.003,-.013)*Args[1].w;
        p.y *= 2;
        float density = .65*noise3(p)+.35*noise3(2.6*p);
        if (Quality > 1) density = .8*density+.2*noise3(7*p);
        cloud = smoothstep(.48,.81,density);
        shade += day*cloud*.16;
    }
    float limb = 1-saturate(dot(n,view));
    float rim = Args[2].y > 0 ? .28*pow(limb,4.0)+.12*pow(limb,12.0) : .14*limb*limb*limb;
    float3 halfv = sun + view;
    float glint = saturate(dot(n,halfv)*rsqrt(max(1e-6,dot(halfv,halfv))));
    float spec = Args[2].z > 0 ? .22*pow(glint,64.0)*(1-.8*cloud) : .13*pow(glint,32.0);
    float highlight = (.26+.74*day)*rim+day*spec;
    float opacity = highlight+(1-highlight)*shade;
    float twilight = saturate(1-abs(sunDot-.05)*4.9)*Args[0].w;
    float3 light = lerp(float3(.36,.65,1),float3(1,.48,.21),twilight*.76);
    float3 tint = lerp(float3(.048,.092,.163),light,highlight/opacity);
    uint4 c = (uint4)round(saturate(float4(tint,opacity))*255);
    Pixels[id.y*Width+id.x] = c.x | (c.y<<8) | (c.z<<16) | (c.w<<24);
}

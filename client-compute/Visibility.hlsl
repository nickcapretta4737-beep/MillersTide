// Four adjacent world-space cells per output word, X fastest, then Y, Z.
// A nonzero byte permits a lower visual update rate. Never remove a mesh.
cbuffer Parameters : register(b0) {
    uint Width, Height, Mode, Quality;
    float4 Args[64];
};
RWStructuredBuffer<uint> Pixels : register(u0);

// 8 x 6 samples at viewport intersections. Each stores linear camera depth.
// Zero includes windows, open air, actors, and unclassified surfaces.
float Depth(uint x, uint y) {
    return Args[3 + y * 2 + (x >> 2)][x & 3];
}
uint Hint(float3 offset) {
    float3 p = float3(dot(offset,Args[0].xyz), dot(offset,Args[1].xyz), dot(offset,Args[2].xyz));
    float2 extent = float2(Args[0].w, Args[1].w);
    float2 halfSize = max(p.z,0) * extent;
    // Include cell radius and clearance for blades near screen edges.
    if (any(abs(p.xy) > halfSize + 10 * (1 + extent))) return 1;
    if (p.z < 14 || any(abs(p.xy) >= halfSize)) return 0;
    float2 uv = (p.xy / halfSize * .5 + .5) * float2(7,5);
    uint2 i = min(uint2(uv),uint2(6,4));
    float4 d = float4(Depth(i.x,i.y),Depth(i.x+1,i.y),
                      Depth(i.x,i.y+1),Depth(i.x+1,i.y+1));
    if (all(d > 0) && all(d + 8 < p.z)) return 2;
    return 0;
}
[numthreads(8,8,1)]
void Shade(uint3 id : SV_DispatchThreadID) {
    if (id.x >= Width || id.y >= Height) return;
    uint index = id.y * Width + id.x;
    uint cell = index * 4;
    float3 p = (float3(cell & 31, (cell >> 5) & 31, cell >> 10) - 15.5) * 4;
    uint packed = 0;
    [unroll] for (uint i=0; i<4; ++i) {
        packed |= Hint(p) << (8*i);
        p.x += 4;
    }
    Pixels[index] = packed;
}

// Inverse coordinates and coverage are constant for this panel orientation.
// Carry the two interpolation steps in integers to preserve the LCD rasterizer's
// exact rounding. Hardware-filtered samples use a different precision.
Texture2D<uint4> scene : register(t0);
Buffer<uint2> coords : register(t1);
RWBuffer<uint> outputImage : register(u0);

int3 blend(int3 a, int3 b, int frac) {
    return a + b + (((b-a)*frac + 16384) >> 15);
}
int3 row(uint p, int fx) {
    int3 a=scene[uint2(p%480,p/480)].rgb;
    int3 b=scene[uint2((p+1)%480,(p+1)/480)].rgb;
    return (blend(a*128, b*128, fx) + 1) >> 1;
}

[numthreads(128, 1, 1)]
void main(uint3 pixel : SV_DispatchThreadID) {
    uint i = pixel.x;
    uint2 map = coords[i];
    uint mask = map.x >> 24;
    if (!mask) { outputImage[i]=0; return; }
    uint start = map.x & 0x00ffffff;
    int fx = int(map.y & 65535) - 32768, fy = int(map.y >> 16) - 32768;
    int3 top = row(start, fx), bottom = row(start+480, fx);
    uint3 value = (blend(top,bottom,fy) + 128) >> 8;
    value = (value * mask + 255) >> 8;
    outputImage[i] = value.r | (value.g << 8) | (value.b << 16) | 0xff000000;
}

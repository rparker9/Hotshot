// Assets/Hotshot/Shaders/Grid.hlsl
//
// A graybox grid, for the Grid shader graph's Custom Function node (Type: File, Name: Grid).
// True to scale on any surface, whatever the mesh's UVs, rotation or scale: slopes, walls and ProBuilder shapes all
// read as metres.
//
//   - Triplanar: a flat grid on each of the three axis planes, blended by the surface normal, so nothing stretches and
//     no UVs are needed.
//   - Space: World (static geometry) or Object (sticks to a moving prop or vehicle; the object's scale is taken out,
//     so a cell is still Cell Size metres).
//   - Three levels: minor lines (Cell Size / Minor Divisions; 0 = none), cell lines, and major lines every Major Every
//     cells (0 = none).
//   - Line widths are in metres: lines are part of the world, so how thick they look also tells you how far away a
//     surface is. Below a pixel wide a line is drawn one pixel wide but fainter in proportion ("pristine grid",
//     Ben Golus), so far away the grid becomes an even tone instead of shimmering. Minor lines fade out completely
//     once their cells are only a few pixels across.
//
// Floating origin: a world-space grid slides when the origin shifts by anything but a whole number of major
// spacings. _HotshotOriginOffset (a global, not a graph property) is added to the world position so it can't: the
// floating-origin system should set it (Shader.SetGlobalVector) to where the current origin sits in the original
// world. Until then it's zero.
//
// Tune the look in the LOOK block below.

#ifndef HOTSHOT_GRID_INCLUDED
#define HOTSHOT_GRID_INCLUDED

float3 _HotshotOriginOffset;   // global: the current origin's place in the original world (m); 0 = not set

// ============================================================
// LOOK
// ============================================================

static const float MINOR_STRENGTH   = 0.45;   // how strongly minor lines show (0..1)
static const float CELL_STRENGTH    = 0.8;    // cell lines
static const float MAJOR_STRENGTH   = 1.0;    // major lines
static const float MINOR_FADE_START = 6.0;    // minor cells this many pixels across start to fade...
static const float MINOR_FADE_END   = 3.0;    // ...and are gone at this many
static const float BLEND_SHARPNESS  = 4.0;    // triplanar: higher = harder change between planes on curves and slopes

// ============================================================
// HELPERS
// ============================================================

// How much of a pixel is covered by grid lines, for a 2D grid of unit cells at uv (0..1).
// width: line width as a share of a cell. Antialiased with the pixel's footprint; thinner than a pixel, a line is
// drawn a pixel wide and fainter, and far away it settles to the share of the cell it covers.
// Out: cellPixels, how many pixels a cell spans (the smaller of the two directions).
float GridCoverage(float2 uv, float width, out float cellPixels)
{
    float4 uvDDXY = float4(ddx(uv), ddy(uv));
    float2 uvDeriv = float2(length(uvDDXY.xz), length(uvDDXY.yw));   // cells per pixel, along u and v
    cellPixels = 1.0 / max(max(uvDeriv.x, uvDeriv.y), 1e-6);

    float2 targetWidth = saturate(width).xx;
    bool2 invertLine = targetWidth > 0.5;
    targetWidth = invertLine ? 1.0 - targetWidth : targetWidth;

    float2 drawWidth = clamp(targetWidth, uvDeriv, 0.5);
    float2 lineAA = max(uvDeriv, 1e-6) * 1.5;
    float2 gridUV = abs(frac(uv) * 2.0 - 1.0);
    gridUV = invertLine ? gridUV : 1.0 - gridUV;

    float2 grid2 = smoothstep(drawWidth + lineAA, drawWidth - lineAA, gridUV);
    grid2 *= saturate(targetWidth / drawWidth);                       // thinner than a pixel: fainter, not wider
    grid2 = lerp(grid2, targetWidth, saturate(uvDeriv * 2.0 - 1.0));  // far away: an even tone
    grid2 = invertLine ? 1.0 - grid2 : grid2;
    return lerp(grid2.x, 1.0, grid2.y);
}

// One plane's lines (minor, cell, major) at a point on it (metres), as one coverage 0..1.
float PlaneLines(float2 p, float cellSize, float minorDivisions, float cellWidth, float minorWidth,
                 float majorEvery, float majorWidth)
{
    float cellPixels;
    float lines = GridCoverage(p / cellSize, cellWidth / cellSize, cellPixels) * CELL_STRENGTH;

    // Always worked out (derivatives need every pixel to run the same code), then weighed in or out.
    float minorSize = cellSize / max(minorDivisions, 1.0);
    float minorPixels;
    float minor = GridCoverage(p / minorSize, minorWidth / minorSize, minorPixels);
    float minorFade = saturate((minorPixels - MINOR_FADE_END) / (MINOR_FADE_START - MINOR_FADE_END));
    float minorOn = minorDivisions >= 1.0 ? 1.0 : 0.0;
    lines = max(lines, minor * minorFade * minorOn * MINOR_STRENGTH);

    float majorSize = cellSize * max(majorEvery, 1.0);
    float majorPixels;
    float major = GridCoverage(p / majorSize, majorWidth / majorSize, majorPixels);
    float majorOn = majorEvery >= 1.0 ? 1.0 : 0.0;
    lines = max(lines, major * majorOn * MAJOR_STRENGTH);

    return lines;
}

// ============================================================
// GRID (Custom Function: Grid)
// ============================================================

// PositionWS / NormalWS: Position and Normal Vector nodes, World. PositionOS / NormalOS: the same, Object.
// ObjectSpace: false = World (static geometry), true = Object (moving props and vehicles).
// Sizes and widths in metres. MinorDivisions 0 = no minor lines; MajorEvery 0 = no major lines.
void Grid_float(float3 PositionWS, float3 PositionOS, float3 NormalWS, float3 NormalOS,
                float4 BaseColor, float4 LineColor, float CellSize, float MinorDivisions,
                float CellLineWidth, float MinorLineWidth, float MajorEvery, float MajorLineWidth,
                float Smoothness, bool ObjectSpace,
                out float3 Color, out float SmoothnessOut)
{
    // Object space in metres: the object's scale (the length of each axis of its matrix) taken back out.
    float4x4 m = GetObjectToWorldMatrix();
    float3 objectScale = float3(length(m._m00_m10_m20), length(m._m01_m11_m21), length(m._m02_m12_m22));

    float3 p = ObjectSpace ? PositionOS * objectScale : PositionWS + _HotshotOriginOffset;
    float3 n = normalize(ObjectSpace ? NormalOS : NormalWS);

    // Triplanar weights: mostly the plane the surface faces.
    float3 w = pow(abs(n), BLEND_SHARPNESS);
    w /= max(w.x + w.y + w.z, 1e-5);

    float cellSize = max(CellSize, 0.01);
    float lines = PlaneLines(p.yz, cellSize, MinorDivisions, CellLineWidth, MinorLineWidth, MajorEvery, MajorLineWidth) * w.x
                + PlaneLines(p.xz, cellSize, MinorDivisions, CellLineWidth, MinorLineWidth, MajorEvery, MajorLineWidth) * w.y
                + PlaneLines(p.xy, cellSize, MinorDivisions, CellLineWidth, MinorLineWidth, MajorEvery, MajorLineWidth) * w.z;

    Color = lerp(BaseColor.rgb, LineColor.rgb, saturate(lines * LineColor.a));
    SmoothnessOut = Smoothness;
}

// Half precision callers get the same thing.
void Grid_half(float3 PositionWS, float3 PositionOS, float3 NormalWS, float3 NormalOS,
               float4 BaseColor, float4 LineColor, float CellSize, float MinorDivisions,
               float CellLineWidth, float MinorLineWidth, float MajorEvery, float MajorLineWidth,
               float Smoothness, bool ObjectSpace,
               out float3 Color, out float SmoothnessOut)
{
    Grid_float(PositionWS, PositionOS, NormalWS, NormalOS, BaseColor, LineColor, CellSize, MinorDivisions,
               CellLineWidth, MinorLineWidth, MajorEvery, MajorLineWidth, Smoothness, ObjectSpace, Color, SmoothnessOut);
}

#endif

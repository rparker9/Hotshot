// Assets/Hotshot/Shaders/VehicleDamage.hlsl
//
// Vehicle damage looks, for Shader Graph Custom Function nodes (Type: File).
//   VehicleBodyDamage  - chipped paint around dents, scrapes, bullet holes  (VehicleBody graph)
//   VehicleGlassDamage - cracks around bullet hits and from crashes         (VehicleGlass graph)
//
// Where the data comes from:
//   - Dent amount: UV3.x, written per vertex by VehicleDamage.Dents.cs (0 = untouched, 1 = pushed Max Push).
//   - Bullet hits: _DamageHoles / _DamageHoleDirs / _DamageHoleCount, set per renderer by VehicleDamage.Holes.cs
//     through a MaterialPropertyBlock. They are NOT graph properties.
//   - Scrapes: _DamageScrape..., the same way, by VehicleDamage.Scrapes.cs.
//   - Cracks from crashes: _DamageGlass..., the same way, by VehicleDamage.Glass.cs.
//
// Units: the car's meshes are imported at scale 100, so object space isn't metres. VehicleDamage sends hits on
// the object's axes but in metres, plus _DamageMetresPerUnit; the shader turns PositionOS into metres the same way.
// So every size in LOOK is in metres.
//
// A hit is a line, not a point: the hit point is on the box colliders, which don't sit exactly on the mesh. So a
// pixel is marked by its distance from the shot's path (within HOLE_REACH of the hit, along the path), like a
// decal projected along the shot. That also marks the inner panel right behind the outer one, which is right for
// a bullet going through a door.
//
// Every edge is a step() on noise: stylized, crisp. Tune the look in the LOOK block below.

#ifndef HOTSHOT_VEHICLE_DAMAGE_INCLUDED
#define HOTSHOT_VEHICLE_DAMAGE_INCLUDED

// Must match VehicleDamage.HoleSlots in C#.
#define VEHICLE_HOLE_SLOTS 32

float4 _DamageHoles[VEHICLE_HOLE_SLOTS];      // xyz = hit point (object axes, metres), w = mark size (m)
float4 _DamageHoleDirs[VEHICLE_HOLE_SLOTS];   // xyz = shot direction (object axes, unit length)
float  _DamageHoleCount;                      // how many entries are in use

// Must match VehicleDamage.ScrapeSlots in C#.
#define VEHICLE_SCRAPE_SLOTS 16

float4 _DamageScrapes[VEHICLE_SCRAPE_SLOTS];        // xyz = middle (object axes, metres), w = radius (m)
float4 _DamageScrapeLengths[VEHICLE_SCRAPE_SLOTS];  // xyz = middle to either end (metres), w = amount 0..1
float4 _DamageScrapeNormals[VEHICLE_SCRAPE_SLOTS];  // xyz = into the body (unit length)
float4 _DamageScrapeSlides[VEHICLE_SCRAPE_SLOTS];   // xyz = which way it slid (unit length)
float  _DamageScrapeCount;                          // how many entries are in use

float4 _DamageGlass;                          // cracks 0..1: x = windows ahead of the split, y = behind it
float4 _DamageGlassSplit;                     // xyz = the vehicle's forward (object axes), w = where the split is (m)

float  _DamageMetresPerUnit;                  // object-space units -> metres (0 = not set yet: treat as 1)

// ============================================================
// LOOK
// ============================================================

// Chipped paint at dents
static const float  CHIP_SCALE      = 8.0;                      // noise cells per metre: higher = smaller chips
static const float  CHIP_AMOUNT     = 1.2;                      // how much paint a full dent chips off
static const float  RIM_WIDTH       = 0.08;                     // dark band just outside each chip
static const float3 RIM_COLOR       = float3(0.12, 0.11, 0.10);
static const float3 BARE_COLOR      = float3(0.1, 0.1, 0.1); // bare metal
static const float  BARE_METALLIC   = 0.8;
static const float  BARE_SMOOTHNESS = 0.45;

// Scrapes (body)
static const float  SCRAPE_FINE     = 45.0;                     // scratches per metre, across the slide: higher = thinner
static const float  SCRAPE_LONG     = 1.5;                      // breaks per metre, along the slide: higher = shorter scratches
static const float  SCRAPE_COVER    = 0.65;                     // how much paint a full scrape takes off
static const float  SCRAPE_OUTSIDE  = 0.15;                     // m the paint may sit outside where it touched
static const float  SCRAPE_INSIDE   = 0.15;                     // m it may sit inside...
static const float  SCRAPE_DENTED   = 0.5;                      // ...and this much more where it's dented in

// Bullet holes (body)
static const float  HOLE_REACH      = 0.25;                     // m along the shot either side of the hit point
static const float  HOLE_CORE       = 0.35;                     // dark hole, as a share of the mark's radius
static const float  HOLE_EDGE_NOISE = 0.3;                      // how ragged the edges are
static const float3 HOLE_COLOR      = float3(0.02, 0.02, 0.02);

// Cracks (glass)
static const float  CRACK_SCALE      = 4.0;                     // crack radius = mark size x this
static const float  CRACK_RAYS       = 9.0;
static const float  CRACK_LINE       = 0.10;                    // ray width, as a share of the gap between rays
static const float  CRACK_RING       = 0.05;                    // ring width, as a share of the gap between rings
static const float3 CRACK_COLOR      = float3(0.9, 0.92, 0.95);
static const float  CRACK_ALPHA      = 0.85;
static const float  CRACK_SMOOTHNESS = 0.1;
static const float  GLASS_REACH      = 0.6;                     // m along the shot: slanted windows sit well inside the box colliders
static const float  WEB_SCALE        = 7.0;                     // crash cracks: pieces per metre: higher = smaller pieces
static const float  WEB_LINE         = 0.07;                    // crack width, as a share of a piece
static const float  WEB_FROST        = 0.35;                    // how white a fully cracked window turns

// ============================================================
// NOISE (value noise, 0..1, the same on every machine)
// ============================================================

float DF_Hash(float3 p)
{
    p = frac(p * 0.3183099 + 0.1);
    p *= 17.0;
    return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
}

float DF_Noise(float3 x)
{
    float3 i = floor(x);
    float3 f = frac(x);
    f = f * f * (3.0 - 2.0 * f);

    return lerp(lerp(lerp(DF_Hash(i + float3(0, 0, 0)), DF_Hash(i + float3(1, 0, 0)), f.x),
                     lerp(DF_Hash(i + float3(0, 1, 0)), DF_Hash(i + float3(1, 1, 0)), f.x), f.y),
                lerp(lerp(DF_Hash(i + float3(0, 0, 1)), DF_Hash(i + float3(1, 0, 1)), f.x),
                     lerp(DF_Hash(i + float3(0, 1, 1)), DF_Hash(i + float3(1, 1, 1)), f.x), f.y), f.z);
}

float3 DF_ToMetres(float3 positionOS)
{
    return positionOS * (_DamageMetresPerUnit > 0.0 ? _DamageMetresPerUnit : 1.0);
}

int DF_HoleCount()
{
    return (int)clamp(_DamageHoleCount, 0.0, (float)VEHICLE_HOLE_SLOTS);
}

/// Where p sits relative to hit i's path. False if it's too far along the path to be marked.
/// perp = offset from the path (perpendicular to it).
bool DF_NearShot(float3 p, int i, float reach, out float3 perp, out float3 dir)
{
    float4 hole = _DamageHoles[i];
    dir = _DamageHoleDirs[i].xyz;
    float3 v = p - hole.xyz;
    float t = dot(v, dir);
    perp = v - t * dir;
    return abs(t) <= reach;
}

// ============================================================
// BODY
// ============================================================

/// 1 where a scrape took the paint off, else 0. Long thin scratches along the slide, on the side that touched.
float DF_Scratched(float3 p, float damage)
{
    float scratched = 0.0;
    int count = (int)clamp(_DamageScrapeCount, 0.0, (float)VEHICLE_SCRAPE_SLOTS);
    [loop]
    for (int i = 0; i < count; i++)
    {
        float3 normal = _DamageScrapeNormals[i].xyz;
        float3 v = p - _DamageScrapes[i].xyz;
        float depth = dot(v, normal);
        if (depth < -SCRAPE_OUTSIDE || depth > SCRAPE_INSIDE + damage * SCRAPE_DENTED) continue;

        // Distance from the patch's middle line, measured on the surface.
        float3 halfLength = _DamageScrapeLengths[i].xyz;
        float3 side = v - halfLength * clamp(dot(v, halfLength) / max(dot(halfLength, halfLength), 1e-6), -1.0, 1.0);
        side -= dot(side, normal) * normal;
        float r = length(side) / max(_DamageScrapes[i].w, 1e-4);
        if (r >= 1.0) continue;

        float amount = _DamageScrapeLengths[i].w * (1.0 - smoothstep(0.5, 1.0, r));
        float3 slide = _DamageScrapeSlides[i].xyz;
        float along = dot(p, slide);
        float n = DF_Noise((p - along * slide) * SCRAPE_FINE + slide * (along * SCRAPE_LONG) + i * 5.17);
        scratched = max(scratched, step(1.0 - amount * SCRAPE_COVER, n));
    }
    return scratched;
}

/// Paint: the paint texture (Base Map). Damage: UV3.x. PositionOS: Position node, Object space.
/// PaintColor, PaintMetallic, PaintSmoothness: the undamaged paint (material properties).
void VehicleBodyDamage_float(float3 Paint, float Damage, float3 PositionOS,
                             float4 PaintColor, float PaintMetallic, float PaintSmoothness,
                             out float3 Color, out float Metallic, out float Smoothness)
{
    float3 p = DF_ToMetres(PositionOS);

    // Chips: paint comes off where the dent amount beats the noise.
    float n = DF_Noise(p * CHIP_SCALE);
    float edge = 1.0 - Damage * CHIP_AMOUNT;
    float chip = step(edge, n);
    float rimWidth = RIM_WIDTH * saturate(Damage * 10.0);   // none on undamaged paint
    float rim = saturate(step(edge - rimWidth, n) - chip);
    chip = max(chip, DF_Scratched(p, Damage));

    // Holes: a dark core inside a ring of bare metal.
    float hole = 0.0;
    float ring = 0.0;
    int count = DF_HoleCount();
    [loop]
    for (int i = 0; i < count; i++)
    {
        float3 perp, dir;
        if (!DF_NearShot(p, i, HOLE_REACH, perp, dir)) continue;

        float radius = max(_DamageHoles[i].w * 0.5, 1e-4);
        float r = length(perp) / radius;                                        // 0 centre, 1 edge of the mark
        r += (DF_Noise(p * 40.0 + i * 7.31) - 0.5) * HOLE_EDGE_NOISE;          // ragged edge

        hole = max(hole, step(r, HOLE_CORE));
        ring = max(ring, step(r, 1.0));
    }
    chip = max(chip, ring);

    Color = lerp(Paint * PaintColor.rgb, RIM_COLOR, rim);
    Color = lerp(Color, BARE_COLOR, chip);
    Color = lerp(Color, HOLE_COLOR, hole);

    float painted = (1.0 - rim) * (1.0 - hole);
    Metallic = lerp(PaintMetallic * painted, BARE_METALLIC * (1.0 - hole), chip);
    Smoothness = lerp(PaintSmoothness * painted, BARE_SMOOTHNESS * (1.0 - hole), chip);
}

// ============================================================
// GLASS
// ============================================================

/// 0 inside a piece of broken glass, 1 on the crack between two pieces.
float DF_CrackWeb(float3 x)
{
    float3 cell = floor(x);
    float nearest = 8.0, second = 8.0;
    [loop]
    for (uint i = 0; i < 27; i++)
    {
        float3 c = cell + float3(i % 3u, (i / 3u) % 3u, i / 9u) - 1.0;
        float3 middle = c + float3(DF_Hash(c), DF_Hash(c + 31.7), DF_Hash(c + 71.3));
        float d = distance(x, middle);
        if (d < nearest) { second = nearest; nearest = d; }
        else second = min(second, d);
    }
    return step(second - nearest, WEB_LINE);
}

/// BaseColor: the glass colour (alpha = see-through amount). Smoothness: the glass smoothness.
/// PositionOS: Position node, Object space.
void VehicleGlassDamage_float(float4 BaseColor, float Smoothness, float3 PositionOS,
                              out float3 Color, out float Alpha, out float SmoothnessOut)
{
    float3 p = DF_ToMetres(PositionOS);
    float mask = 0.0;

    // Crashes: a web of cracks that spreads over the window, then frosts it.
    float crash = dot(p, _DamageGlassSplit.xyz) > _DamageGlassSplit.w ? _DamageGlass.x : _DamageGlass.y;
    if (crash > 0.0)
    {
        float spread = step(DF_Noise(p * 3.0 + 11.0), 0.15 + crash * 0.85);
        mask = max(DF_CrackWeb(p * WEB_SCALE) * spread, crash * spread * WEB_FROST);
    }

    int count = DF_HoleCount();
    [loop]
    for (int i = 0; i < count; i++)
    {
        float3 perp, dir;
        if (!DF_NearShot(p, i, GLASS_REACH, perp, dir)) continue;

        float radius = max(_DamageHoles[i].w * CRACK_SCALE, 1e-4);
        float dist = length(perp);
        if (dist > radius) continue;

        // A flat frame around the shot's path, so rays spread around it whatever the window's angle.
        float3 helper = abs(dir.y) < 0.99 ? float3(0, 1, 0) : float3(1, 0, 0);
        float3 tangent = normalize(cross(dir, helper));
        float3 bitangent = cross(dir, tangent);
        float angle = atan2(dot(perp, bitangent), dot(perp, tangent)) / 6.2831853 + 0.5;   // 0..1 around

        float seed = i * 1.37 + _DamageHoles[i].x * 3.1;

        // Rays, bent a little by noise along their length.
        float wobble = (DF_Noise(float3(dist * 6.0, seed, 0.0)) - 0.5) * 0.6;
        float f = frac(angle * CRACK_RAYS + wobble);
        float ray = step(abs(f - 0.5), CRACK_LINE * 0.5);

        // Broken rings at thirds of the radius.
        float ringPhase = frac(dist / radius * 3.0);
        float ring = step(1.0 - CRACK_RING, ringPhase) * step(0.5, DF_Noise(float3(angle * CRACK_RAYS, seed, 5.0)));

        // Shattered core.
        float core = step(dist, radius * 0.12);

        mask = max(mask, max(max(ray, ring), core));
    }

    Color = lerp(BaseColor.rgb, CRACK_COLOR, mask);
    Alpha = lerp(BaseColor.a, CRACK_ALPHA, mask);
    SmoothnessOut = lerp(Smoothness, CRACK_SMOOTHNESS, mask);
}

#endif // HOTSHOT_VEHICLE_DAMAGE_INCLUDED

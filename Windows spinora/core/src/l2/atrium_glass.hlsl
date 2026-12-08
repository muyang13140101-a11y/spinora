// Exact 1:1 Atrium Liquid Glass Shader (analytical G3 contour, C3 smooth union smin,
// circular lens rim refraction, RGB chromatic dispersion, 5-tap mip blur, pre-tint Vibrancy,
// dual-side Fresnel specular rim + glow + sheen + anti-muddy bevel, press ripple, soft drop shadow).

cbuffer GlassParams : register(b0)
{
    float2 Size;           // swapchain size in px
    float2 RoiOrigin;      // surface origin inside the background ROI texture
    float2 RoiSize;        // ROI texture size
    float Radius;          // corner radius in px
    float Edge;            // width of the refracting rim in px
    float Refract;         // max sample displacement in px
    float Dispersion;      // relative channel spread of the displacement
    float BlurLod;         // mip level used for the blurred backdrop
    float TintMix;
    float4 Tint;
    float Highlight;
    float Shadow;
    float2 LightDir;       // unit vector pointing towards the light
    float Inset;           // shadow room around the shape (sets the shadow's softness)
    float BlurMix;         // 0 = sharp backdrop, 1 = fully blurred
    float Fade;            // 0 = the glass as is, 1 = gone
    float Rotate;          // radians, clockwise about the shape's centre
    float4 Shape;          // the glass shape in surface px: left, top, right, bottom
    float4 Ripple;         // press ripple: centre x, y (surface px), ring radius, strength (0 = none)
    float4 PartRect[10];   // melting parts (PartCount > 0): left, top, right, bottom
    float4 PartRadii[10];  // their corner radii: top left, top right, bottom right, bottom left
    float PartCount;
    float Melt;            // width of the smooth union in px
    float PartMix;         // 0: the parts, 1: the rounded rectangle Shape
    float Pad1;
    float4 Tail;           // Callout pointer: tip x, base half width, height below Shape.w, overlap inside body
    float4 Wave;           // Hover wave lift: centre x, support half width, upward height, unused (px)
    float4 FromArea;       // _11, _12, _21, _22
    float2 FromAreaOffset; // _31, _32
    float2 Pad2;
};

Texture2D Bg : register(t0);
SamplerState Linear : register(s0);

struct VSOut {
    float4 pos : SV_Position;
    float2 uv : TEXCOORD0;
};

VSOut VS(uint id : SV_VertexID)
{
    VSOut o;
    float2 uv = float2((id << 1) & 2, id & 2);
    o.uv = uv;
    o.pos = float4(uv * float2(2, -2) + float2(-1, 1), 0, 1);
    return o;
}

// Analytical G3 continuous-curvature corner family: F(x,y) = f(x/L) + f(y/L) - 1 = 0,
// f(t) = t^4 / (a + (1-a)t^2). At t=0: f = f' = f'' = f''' = 0 => strict G3 join!
float2 cornerProfile(float2 b, float r)
{
    r = clamp(r, 0, min(b.x, b.y));
    float reach = min(r * 1.6, min(b.x, b.y));
    float v = 1 - 0.2928932188134525 * r / max(reach, 1e-12);
    float v2 = v * v;
    float a = (b.x == b.y && r == b.x) ? 0 : max(0.02, (2 * v2 * v2 - v2) / max(1 - v2, 1e-12));
    return float2(reach, a);
}

float cornerEdge(float2 q, float2 profile)
{
    float r = profile.x, a = profile.y;
    if (r <= 0 || min(q.x, q.y) <= 0)
        return max(q.x, q.y) - r;
    float2 v = q / r, v2 = v * v;
    float2 den = a + (1 - a) * v2;
    float2 derivative = 2 * v * v2 * (2 * a + (1 - a) * v2) / (den * den);
    return (dot(v2 * v2 / den, 1) - 1) * r / max(length(derivative), 1e-12);
}

float sdCorner(float2 q, float r, float a)
{
    if (min(q.x, q.y) <= 0)
        return max(q.x, q.y) - r;
    if (r <= 0)
        return length(q);
    float n = length(q);
    float2 v = 0, derivative = 0;
    [unroll] for (int i = 0; i < 4; ++i)
    {
        v = q / n;
        float2 v2 = v * v;
        float2 denominator = a + (1 - a) * v2;
        float2 f = v2 * v2 / denominator;
        derivative = 2 * v * v2 * (2 * a + (1 - a) * v2) / (denominator * denominator);
        n *= 1 + (f.x + f.y - 1) / max(dot(v, derivative), 1e-12);
    }
    return (n - r) * dot(v, derivative) / max(length(derivative), 1e-12);
}

float sdRoundRect(float2 p, float2 b, float r, bool edge)
{
    float2 profile = cornerProfile(b, r);
    float2 q = abs(p) - b + profile.x;
    return edge ? cornerEdge(q, profile) : sdCorner(q, profile.x, profile.y);
}

float sdRoundRect4(float2 p, float2 b, float4 r, bool edge)
{
    float rr = p.x < 0 ? (p.y < 0 ? r.x : r.w) : (p.y < 0 ? r.y : r.z);
    rr = min(rr, min(b.x, b.y));
    return sdRoundRect(p, b, rr, edge);
}

// C3 polynomial smooth minimum: shapes melt smoothly within k px.
float smin(float a, float b, float k)
{
    if (a - b <= -k)
        return a;
    if (a - b >= k)
        return b;
    float x = (a - b) / k, x2 = x * x;
    float p = (8 + x2 * (3 + x2 * (13 + x2 * (-11 + 3 * x2)))) / 32;
    return (a + b) * 0.5 - k * p;
}

float sdTail(float2 px)
{
    float width = Shape.z - Shape.x;
    float margin = max(0.5, Tail.w * 0.25);
    float halfWidth = min(Tail.y, max(0.5, width * 0.5 - margin));
    float centre = clamp(Tail.x, Shape.x + halfWidth + margin, max(Shape.x + halfWidth + margin, Shape.z - halfWidth - margin));
    float2 a = float2(centre - halfWidth, Shape.w - Tail.w);
    float2 b = float2(centre + halfWidth, a.y), c = float2(Tail.x, Shape.w + Tail.z);
    float2 e0 = b - a, e1 = c - b, e2 = a - c;
    float2 v0 = px - a, v1 = px - b, v2 = px - c;
    float2 q0 = v0 - e0 * saturate(dot(v0, e0) / max(dot(e0, e0), 1e-12));
    float2 q1 = v1 - e1 * saturate(dot(v1, e1) / max(dot(e1, e1), 1e-12));
    float2 q2 = v2 - e2 * saturate(dot(v2, e2) / max(dot(e2, e2), 1e-12));
    float distance = sqrt(min(dot(q0, q0), min(dot(q1, q1), dot(q2, q2))));
    bool inside = e0.x * v0.y - e0.y * v0.x >= 0 && e1.x * v1.y - e1.y * v1.x >= 0 && e2.x * v2.y - e2.y * v2.x >= 0;
    return inside ? -distance : distance;
}

float2 fromArea(float2 px) { return px.x * FromArea.xy + px.y * FromArea.zw + FromAreaOffset; }

float2 toArea(float2 p)
{
    p -= FromAreaOffset;
    return float2(p.x * FromArea.x + p.y * FromArea.y, p.x * FromArea.z + p.y * FromArea.w);
}

float localProximity(float2 px)
{
    if (Wave.z <= 1e-4)
        return 0.0;
    float2 ptr = float2(Wave.x, Wave.w) + Pad2 * (Wave.y * 0.12);
    float r = length(px - ptr) / max(Wave.y, 1.0);
    float u = saturate(1.0 - r);
    return u * u * u * (u * (u * 6.0 - 15.0) + 10.0);
}

float ShapeDistance(float2 px, bool edge, bool basic)
{
    px = fromArea(px);
    if (Rotate != 0) {
        float2 o = (Shape.xy + Shape.zw) * 0.5, q = px - o;
        float c = cos(Rotate), s = sin(Rotate);
        px = o + float2(q.x * c + q.y * s, q.y * c - q.x * s);
    }
    edge = edge && (basic || PartCount < 0.5);
    float2 c = px - (Shape.xy + Shape.zw) * 0.5;
    float2 b = max((Shape.zw - Shape.xy) * 0.5, 1);
    float r = min(Radius, min(b.x, b.y));
    float d = sdRoundRect(c, b, r, edge);
    if (!basic && PartCount > 0.5) {
        float card = d;
        d = 1e6;
        [loop] for (int i = 0; i < 10; ++i)
        {
            if (float(i) < PartCount) {
                float4 pr = PartRect[i];
                float di = sdRoundRect4(px - (pr.xy + pr.zw) * 0.5, max((pr.zw - pr.xy) * 0.5, 1), PartRadii[i], edge);
                d = Melt > 0.01 ? smin(d, di, Melt) : min(d, di);
            }
        }
        d = lerp(d, card, PartMix);
    }
    if (!basic && Tail.z > 0)
        d = min(d, sdTail(px));
    if (!basic && Wave.z > 1e-4) {
        float prox = localProximity(px);
        float maxBulge = max(Inset * 0.56, 1.5);
        d -= min(Wave.z, maxBulge) * prox;
    }
    return d;
}

float Dist(float2 px, bool basic) { return ShapeDistance(px, false, basic); }

float3 bg(float2 px, float lod) { return Bg.SampleLevel(Linear, (px + RoiOrigin) / RoiSize, lod).rgb; }

float3 blurred(float2 px)
{
    float s = exp2(BlurLod) * 0.75;
    float3 c = bg(px, BlurLod) * 0.4;
    c += bg(px + float2(s, 0), BlurLod) * 0.15;
    c += bg(px - float2(s, 0), BlurLod) * 0.15;
    c += bg(px + float2(0, s), BlurLod) * 0.15;
    c += bg(px - float2(0, s), BlurLod) * 0.15;
    return c;
}

float3 sharpBackdrop(float2 px, float2 off, float disp)
{
    float3 sharp;
    sharp.r = bg(px + off * (1 + disp), 0).r;
    sharp.g = bg(px + off, 0).g;
    sharp.b = bg(px + off * (1 - disp), 0).b;
    return sharp;
}

float4 PSImpl(VSOut i, bool basic)
{
    float2 px = i.uv * Size;
    float d = Dist(px, basic);

    float shadowA = 0;
    if (d >= 0 && Inset > 0.5 && Shadow > 0.001) {
        float ds = Dist(px - float2(0, Inset * 0.16), basic);
        float edgeFade = 1 - smoothstep(Inset * 0.50, max(Inset - 0.5, 1.0), d);
        float dist = (max(ds, 0) * 0.75 + d * 0.25) / max(Inset * 0.34, 1.0);
        shadowA = Shadow * exp(-dist * (0.85 + 0.30 * dist)) * edgeFade;
    }

    // Exact unified SDF + 4x Rotated-Grid Super-Sampling (RGSS) on the boundary band
    // eliminates curved-corner and hover-wave stair-stepping with zero interior cost.
    float cov;
    if (d <= -2.0) {
        cov = 1.0;
    } else if (d >= 2.0) {
        cov = 0.0;
    } else {
        float aa = max(length(float2(ddx_fine(d), ddy_fine(d))), 1.0) * 0.62;
        float c0 = smoothstep(aa, -aa, Dist(px + float2(-0.125, -0.375), basic));
        float c1 = smoothstep(aa, -aa, Dist(px + float2( 0.375, -0.125), basic));
        float c2 = smoothstep(aa, -aa, Dist(px + float2(-0.375,  0.125), basic));
        float c3 = smoothstep(aa, -aa, Dist(px + float2( 0.125,  0.375), basic));
        cov = 0.25 * (c0 + c1 + c2 + c3);
    }
    float keep = saturate(1 - Fade);
    shadowA *= keep;
    if (cov <= 0.001)
        return float4(0, 0, 0, shadowA);

    float e = 0.75;
    float2 g = float2(
        Dist(px + float2(e, 0), basic) - Dist(px - float2(e, 0), basic),
        Dist(px + float2(0, e), basic) - Dist(px - float2(0, e), basic));
    float gl = length(g);
    float2 n = gl > 1e-5 ? g / gl : float2(0, 0);

    float depth = max(-d, 0.0);
    float prox = basic ? 0.0 : localProximity(px);
    float localAmp = basic ? 0.0 : saturate(Wave.z / 4.2) * prox;
    float effEdge = Edge * (1.0 + 0.32 * localAmp);
    float effRefract = Refract * (1.0 + 0.42 * localAmp);
    float t = saturate(1 - depth / max(effEdge, 1));
    float profile = 1 - sqrt(saturate(1 - t * t)); // circular lens cross-section
    float2 off = -n * effRefract * profile;

    float ring = 0;
    if (Ripple.w > 0) {
        float2 dv = px - toArea(Ripple.xy);
        float dl = length(dv);
        float w = max(Ripple.z * 0.30, 6);
        float x = (dl - Ripple.z) / w;
        ring = exp(-x * x) * Ripple.w;
        float2 dir = dl > 1e-3 ? dv / dl : float2(0, 0);
        off += dir * ring * (6 + effRefract * 0.35);
        off -= dv * 0.06 * Ripple.w * saturate(1 - dl / max(Ripple.z, 1));
    }

    float velMag = basic ? 0.0 : saturate(length(Pad2));
    float rimZone = saturate(1.0 - depth / max(effEdge, 1.0));
    float effDisp = Dispersion + (velMag * 0.24 * prox + ring * 0.26) * rimZone;

    float3 col;
    if (BlurMix <= 0)
        col = sharpBackdrop(px, off, effDisp);
    else {
        float3 blurCol = blurred(px + off);
        if (!basic && (velMag > 0.01 || ring > 0.01)) {
            float2 ca = off * (effDisp * 0.35);
            blurCol.r = lerp(blurCol.r, bg(px + off + ca, BlurLod).r, 0.45);
            blurCol.b = lerp(blurCol.b, bg(px + off - ca, BlurLod).b, 0.45);
        }
        col = BlurMix >= 1 ? blurCol : lerp(sharpBackdrop(px, off, effDisp), blurCol, BlurMix);
    }

    // Pre-tint Vibrancy boost (as on macOS/Atrium)
    float luma = dot(col, float3(0.2126, 0.7152, 0.0722));
    col = lerp(luma.xxx, col, 1.0 + 0.22 * Highlight) * (1.0 + 0.04 * Highlight);

    // Sample refracted backdrop chromaticity BEFORE tinting so specular rim can dynamically follow background + cover hue
    float3 envBase = max(col, float3(0.06, 0.06, 0.06));
    float envMax = max(envBase.r, max(envBase.g, envBase.b));
    float3 envNorm = envBase / max(envMax, 1e-4);
    float3 dynamicEnvRim = lerp(float3(1.0, 1.0, 1.0), lerp(envNorm, float3(1.0, 1.0, 1.0), 0.42), 0.58);

    // Subtle crystal Beer-Lambert optical tinting (preserves liquid refraction & clarity!)
    float tintMax = max(Tint.r, max(Tint.g, Tint.b));
    float tintMin = min(Tint.r, min(Tint.g, Tint.b));
    float tintChroma = tintMax - tintMin;
    float tintNonWhite = saturate(max(tintChroma * 1.35, (1.0 - tintMax) * 0.90));
    float3 absorption = exp(-(1.0 - Tint.rgb) * (0.45 + 0.65 * TintMix));
    float3 transmitted = col * absorption;
    float washMix = saturate(TintMix + tintNonWhite * 0.10 * (1.0 - TintMix));
    col = lerp(transmitted, Tint.rgb, washMix);

    // Dynamic directional studio key light: rotates smoothly toward pointer when hovering,
    // resting at top-left LightDir otherwise. ONLY the light-facing edge illuminates;
    // the opposite (back) edge sinks cleanly into optical shadow (zero 360-degree uniform white outline!).
    float2 shapeCenterSurf = (Shape.xy + Shape.zw) * 0.5;
    float2 dynLight = LightDir;
    float hoverWeight = basic ? 0.0 : saturate(Wave.z / 3.8);
    if (hoverWeight > 0.001) {
        float2 ptrVec = float2(Wave.x, Wave.w) - shapeCenterSurf;
        float ptrLen = length(ptrVec);
        float2 ptrDir = ptrLen > 2.0 ? (ptrVec / ptrLen) : float2(cos(Pad1), sin(Pad1));
        dynLight = normalize(lerp(LightDir, ptrDir, hoverWeight * 0.92));
    }

    float ndl = dot(n, dynLight);
    float lit = saturate(ndl);
    float litWide = pow(lit, 1.85);   // silky flowing light-facing rim
    float litCore = pow(lit, 5.5);    // crisp liquid-specular hotspot at exact light angle
    float backShade = pow(saturate(-ndl), 1.55); // back edge sinks softly into shadow

    // Dual-feathered specular ridge: softly ramps up inside the anti-aliased silhouette (0 -> 0.95px)
    // and decays inward (0.95 -> 2.85px), eliminating high-contrast stair-stepping on curved arcs & flowing waves.
    float rimLine = smoothstep(0.0, 0.95, depth) * (1.0 - smoothstep(0.95, 2.85, depth));
    float glow = saturate(1.0 - depth / max(effEdge * 1.5, 1.0));
    float3 rimTint = lerp(dynamicEnvRim, Tint.rgb, 0.45 * tintNonWhite);

    // Light-facing specular rim + inner liquid glow (zero uniform ambient ring!)
    col += rimTint * (Highlight * rimLine * (0.92 * litWide + 0.68 * litCore));
    col += rimTint * (Highlight * glow * glow * litWide * 0.22);

    // Back-facing edge sinks into subtle depth shadow for true 3D curved glass volume
    col *= 1.0 - backShade * rimLine * (0.28 + 0.14 * Shadow);
    col *= 1.0 - backShade * glow * (0.10 + 0.08 * Shadow);

    // Directional surface sheen rotating with dynLight
    float2 shapeA = toArea(Shape.xy), shapeB = toArea(Shape.zw);
    float2 areaCenter = (shapeA + shapeB) * 0.5;
    float2 areaHalf = max(abs(shapeB - shapeA) * 0.5, float2(1.0, 1.0));
    float2 relPos = (px - areaCenter) / areaHalf;
    float sheen = saturate(dot(relPos, dynLight) * 0.5 + 0.35);
    col += rimTint * (Highlight * 0.042 * sheen * sheen);

    if (!basic && (localAmp > 0.001 || ring > 0.001)) {
        if (localAmp > 0.001) {
            float2 toPtr = float2(Wave.x, Wave.w) - px;
            float toPtrLen = length(toPtr);
            float2 toPtrDir = toPtrLen > 1e-3 ? toPtr / toPtrLen : n;
            // Strictly directional hover highlight: only the rim facing the pointer catches the glint
            float ptrFacing = pow(saturate(dot(n, toPtrDir)), 2.2);
            col += rimTint * (Highlight * rimLine * localAmp * 0.88 * ptrFacing);
            col += rimTint * (Highlight * glow * glow * localAmp * 0.32 * ptrFacing);
        }
        if (ring > 0.001) {
            col += rimTint * (Highlight * rimLine * ring * 0.55 * (0.25 + 0.75 * litWide));
        }
    }

    // Anti-muddy bevel shade: deepens gently on the shadow side while staying crystal clear on the lit side
    float band = smoothstep(0.0, max(Edge * 0.5, 0.5), depth) * (1 - smoothstep(max(Edge * 0.5, 0.5), max(Edge * 1.3, 1.0), depth));
    float colLuma = dot(saturate(col), float3(0.2126, 0.7152, 0.0722));
    float shadeWeight = 0.045 * (1 - smoothstep(0.55, 0.90, colLuma)) * (1 - 0.75 * TintMix);
    col *= 1 - shadeWeight * band * backShade;
    col += ring * 0.10 * (0.4 + Highlight);

    float4 glass = float4(saturate(col) * cov, cov) * keep;
    return glass + (1 - cov) * float4(0, 0, 0, shadowA);
}

float4 PS(VSOut i) : SV_Target { return PSImpl(i, false); }
float4 PSBasic(VSOut i) : SV_Target
{
    float2 px = fromArea(i.uv * Size);
    if (Rotate != 0)
        return PSImpl(i, false);
    float boundary = min(min(px.x - Shape.x, Shape.z - px.x), min(px.y - Shape.y, Shape.w - px.y));
    if (boundary <= max(Edge, 4.0))
        return PSImpl(i, false);
    return PSImpl(i, true);
}

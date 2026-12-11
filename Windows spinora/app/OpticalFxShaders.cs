using ComputeSharp;
using ComputeSharp.D2D1;

namespace SpinoraNative;

/// <summary>
/// 1. 极光幕布舞 — HLSL GPU 多层谐波流体极光着色器 (D2D1 PixelShader 5.0)
/// </summary>
[D2DInputCount(0)]
[D2DRequiresScenePosition]
[D2DShaderProfile(D2D1ShaderProfile.PixelShader50)]
[D2DGeneratedPixelShaderDescriptor]
internal readonly partial struct AuroraCurtainShader(
    float width,
    float height,
    float omega,
    float intensity,
    float zoneCenterY,
    float zoneHalfH,
    int colorMode) : ID2D1PixelShader
{
    public float4 Execute()
    {
        float2 pos = D2D.GetScenePosition().XY;
        float2 uv = new float2(pos.X / Hlsl.Max(width, 1.0f), pos.Y / Hlsl.Max(height, 1.0f));

        // Vertical envelope focused around lyric zone (or full upper/mid field)
        float distY = Hlsl.Abs(uv.Y - zoneCenterY) / Hlsl.Max(zoneHalfH, 0.18f);
        float envY = Hlsl.Exp(-distY * distY * 1.45f);

        // Multi-harmonic domain-warped aurora curtains (seamless over omega in [0, 2pi))
        float w1 = Hlsl.Sin(uv.X * 5.5f + omega + Hlsl.Sin(uv.Y * 3.2f - omega));
        float w2 = Hlsl.Sin(uv.X * 11.3f - omega * 2.0f + w1 * 0.95f);
        float w3 = Hlsl.Cos(uv.X * 19.7f + omega * 1.0f + w2 * 0.7f);

        float curtain = Hlsl.Saturate(0.5f + 0.34f * w1 + 0.24f * w2 + 0.16f * w3);
        curtain = Hlsl.Pow(curtain, 2.2f);

        // Vertical luminous streaks (rayed aurora pillars)
        float rays = 0.65f + 0.35f * Hlsl.Sin(uv.X * 42.0f + w1 * 2.8f + omega);
        float verticalFade = Hlsl.SmoothStep(zoneCenterY - zoneHalfH * 1.35f, zoneCenterY, uv.Y)
                           * (1.0f - Hlsl.SmoothStep(zoneCenterY + zoneHalfH * 0.45f, zoneCenterY + zoneHalfH * 1.45f, uv.Y));

        float energy = curtain * rays * (0.45f * envY + 0.55f * verticalFade) * intensity;

        float3 c1;
        float3 c2;
        if (colorMode == 1)
        {
            // Rose / Violet / Magenta Aurora
            c1 = new float3(0.95f, 0.35f, 0.72f);
            c2 = new float3(0.45f, 0.32f, 0.98f);
        }
        else if (colorMode == 2)
        {
            // Warm Amber / Emerald
            c1 = new float3(0.22f, 0.92f, 0.68f);
            c2 = new float3(0.98f, 0.68f, 0.30f);
        }
        else
        {
            // Classic Borealis Emerald -> Cyan -> Violet
            c1 = new float3(0.16f, 0.95f, 0.66f);
            c2 = new float3(0.24f, 0.68f, 0.98f);
        }

        float mixT = Hlsl.Saturate(0.5f + 0.5f * Hlsl.Sin(uv.X * 4.0f + w2 + omega));
        float3 col = Hlsl.Lerp(c1, c2, mixT);
        // Subtle violet crown at top of curtain
        float crown = Hlsl.Saturate((zoneCenterY - uv.Y) / Hlsl.Max(zoneHalfH, 0.2f));
        col = Hlsl.Lerp(col, new float3(0.66f, 0.34f, 0.96f), crown * 0.42f);

        float alpha = Hlsl.Clamp(energy * 0.62f, 0.0f, 0.78f);
        return new float4(col * alpha, alpha);
    }
}

/// <summary>
/// 2. 水波流动影 — HLSL GPU 光学水波焦散 (Caustics) 着色器
/// </summary>
[D2DInputCount(0)]
[D2DRequiresScenePosition]
[D2DShaderProfile(D2D1ShaderProfile.PixelShader50)]
[D2DGeneratedPixelShaderDescriptor]
internal readonly partial struct LiquidCausticsShader(
    float width,
    float height,
    float omega,
    float densityScale,
    float intensity,
    float3 tintRgb) : ID2D1PixelShader
{
    public float4 Execute()
    {
        float2 pos = D2D.GetScenePosition().XY;
        float minS = Hlsl.Max(Hlsl.Min(width, height), 1.0f);
        float2 uv = (pos - 0.5f * new float2(width, height)) / minS;
        float2 p = uv * (4.8f * densityScale);

        // Iterative wave-interference caustic network (seamless over omega)
        float2 iter = p;
        float c = 0.0f;
        float inten = 0.055f;

        for (int i = 0; i < 4; i++)
        {
            float fi = (float)(i + 1);
            float t = omega * ((i & 1) == 0 ? 1.0f : -1.0f) + fi * 1.3f;
            float2 q = iter + new float2(
                Hlsl.Cos(t - iter.X) + Hlsl.Sin(t + iter.Y),
                Hlsl.Sin(t - iter.Y) + Hlsl.Cos(t + iter.X));
            float denom = Hlsl.Max(Hlsl.Length(new float2(
                p.X / Hlsl.Max(Hlsl.Abs(Hlsl.Sin(q.X + omega)) + 0.08f, 0.08f),
                p.Y / Hlsl.Max(Hlsl.Cos(q.Y + omega) + 1.08f, 0.08f))), 0.15f);
            c += 1.0f / denom;
            iter = q * 1.18f;
        }

        c *= inten;
        float sharp = Hlsl.Pow(Hlsl.Saturate(1.18f - c), 4.2f);
        float glow = Hlsl.Pow(Hlsl.Saturate(1.0f - c * 0.72f), 1.8f) * 0.25f;
        float lum = (sharp * 0.85f + glow) * intensity;

        float3 col = Hlsl.Lerp(tintRgb, new float3(0.92f, 0.98f, 1.0f), Hlsl.Saturate(sharp * 0.75f));
        float alpha = Hlsl.Clamp(lum * 0.55f, 0.0f, 0.72f);
        return new float4(col * alpha, alpha);
    }
}

/// <summary>
/// 3. 胶片暖漏光 — HLSL GPU 35mm 暗房 Halation 与有机光晕着色器
/// </summary>
[D2DInputCount(0)]
[D2DRequiresScenePosition]
[D2DShaderProfile(D2D1ShaderProfile.PixelShader50)]
[D2DGeneratedPixelShaderDescriptor]
internal readonly partial struct FilmLeakHalationShader(
    float width,
    float height,
    float omega,
    float intensity,
    int colorScheme) : ID2D1PixelShader
{
    public float4 Execute()
    {
        float2 pos = D2D.GetScenePosition().XY;
        float2 uv = new float2(pos.X / Hlsl.Max(width, 1.0f), pos.Y / Hlsl.Max(height, 1.0f));

        // Sweeping organic edge light-leak centers (seamless over omega)
        float2 c1 = new float2(0.08f + 0.12f * Hlsl.Sin(omega), 0.22f + 0.18f * Hlsl.Cos(omega));
        float2 c2 = new float2(0.92f + 0.08f * Hlsl.Cos(omega), 0.76f + 0.16f * Hlsl.Sin(omega));
        float2 c3 = new float2(0.45f + 0.28f * Hlsl.Sin(omega + 1.2f), 0.04f + 0.06f * Hlsl.Cos(omega));

        float d1 = Hlsl.Length((uv - c1) * new float2(1.0f, 0.62f));
        float d2 = Hlsl.Length((uv - c2) * new float2(1.1f, 0.58f));
        float d3 = Hlsl.Length((uv - c3) * new float2(0.75f, 1.25f));

        float g1 = Hlsl.Exp(-d1 * d1 * 5.2f);
        float g2 = Hlsl.Exp(-d2 * d2 * 6.0f);
        float g3 = Hlsl.Exp(-d3 * d3 * 7.5f);

        // Subtle organic wave banding along film edge
        float band = 0.85f + 0.15f * Hlsl.Sin(uv.Y * 14.0f + omega * 2.0f + uv.X * 6.0f);

        float3 warm1;
        float3 warm2;
        float3 warm3;
        if (colorScheme == 1)
        {
            // Teal & Orange Cinema Leak
            warm1 = new float3(1.0f, 0.44f, 0.12f);
            warm2 = new float3(0.14f, 0.78f, 0.86f);
            warm3 = new float3(1.0f, 0.76f, 0.34f);
        }
        else if (colorScheme == 2)
        {
            // Neon Magenta & Amber
            warm1 = new float3(0.98f, 0.22f, 0.54f);
            warm2 = new float3(0.58f, 0.24f, 0.96f);
            warm3 = new float3(1.0f, 0.58f, 0.22f);
        }
        else
        {
            // Classic 35mm Crimson / Amber Halation
            warm1 = new float3(1.0f, 0.28f, 0.10f);
            warm2 = new float3(1.0f, 0.66f, 0.20f);
            warm3 = new float3(0.96f, 0.18f, 0.26f);
        }

        float3 col = (warm1 * g1 + warm2 * g2 * 0.85f + warm3 * g3 * 0.70f) * band;
        float alpha = Hlsl.Clamp((g1 * 0.62f + g2 * 0.52f + g3 * 0.44f) * intensity, 0.0f, 0.74f);
        return new float4(col * alpha, alpha);
    }
}

/// <summary>
/// 4. 玻璃雨滴落 — HLSL GPU 物理水珠法线光影、月牙高光与下滑水痕着色器
/// </summary>
[D2DInputCount(0)]
[D2DRequiresScenePosition]
[D2DShaderProfile(D2D1ShaderProfile.PixelShader50)]
[D2DGeneratedPixelShaderDescriptor]
internal readonly partial struct RaindropGlassShader(
    float width,
    float height,
    float phase,
    float densityScale,
    float intensity) : ID2D1PixelShader
{
    private static float Hash21(float2 p)
    {
        p = Hlsl.Frac(p * new float2(123.34f, 345.45f));
        p += Hlsl.Dot(p, p + 34.345f);
        return Hlsl.Frac(p.X * p.Y);
    }

    public float4 Execute()
    {
        float2 pos = D2D.GetScenePosition().XY;
        float minS = Hlsl.Max(Hlsl.Min(width, height), 1.0f);
        float2 uv = pos / minS;

        float4 accum = new float4(0.0f, 0.0f, 0.0f, 0.0f);

        // Two depth layers of raindrops + sliding trails
        for (int layer = 0; layer < 2; layer++)
        {
            float gridScale = (layer == 0 ? 7.5f : 13.0f) * densityScale;
            float2 st = uv * new float2(gridScale, gridScale * 0.62f);

            // Seamless vertical scroll over phase in [0, 1)
            float fall = phase * (layer == 0 ? 1.0f : 2.0f);
            st.Y -= fall * 2.0f;

            float2 id = Hlsl.Floor(st);
            float2 f = Hlsl.Frac(st) - 0.5f;

            float rnd = Hash21(id + (float)layer * 19.3f);
            if (rnd > 0.38f)
            {
                float wiggle = Hlsl.Sin(st.Y * 4.2f + rnd * 6.283f) * 0.14f;
                float2 dropPos = new float2((rnd - 0.68f) * 0.55f + wiggle, 0.0f);
                float2 d = f - dropPos;
                d.Y *= 0.82f; // slight teardrop elongation

                float r = (layer == 0 ? 0.16f : 0.12f) * (0.75f + 0.5f * Hlsl.Frac(rnd * 17.3f));
                float dist = Hlsl.Length(d);

                if (dist < r)
                {
                    // Spherical glass droplet normal
                    float2 n = d / Hlsl.Max(r, 0.001f);
                    float nz = Hlsl.Sqrt(Hlsl.Max(1.0f - Hlsl.Dot(n, n), 0.0f));

                    // Top-left specular highlight + bottom internal caustic crescent
                    float spec = Hlsl.Pow(Hlsl.Saturate(Hlsl.Dot(new float3(n, nz), Hlsl.Normalize(new float3(-0.45f, -0.55f, 0.70f)))), 18.0f);
                    float bottomCaustic = Hlsl.Saturate(n.Y * 1.15f) * (1.0f - nz * 0.65f);
                    float rimShadow = Hlsl.SmoothStep(r * 0.68f, r, dist) * Hlsl.Saturate(-n.Y * 0.8f + 0.2f);

                    float dropAlpha = Hlsl.SmoothStep(r, r * 0.78f, dist);
                    float3 dropCol = new float3(0.92f, 0.96f, 1.0f) * (spec * 0.95f + bottomCaustic * 0.42f)
                                   + new float3(0.06f, 0.09f, 0.14f) * rimShadow * 0.45f;
                    float a = Hlsl.Saturate((spec * 0.85f + bottomCaustic * 0.36f + rimShadow * 0.25f) * dropAlpha * intensity);
                    accum += new float4(dropCol * a, a);
                }

                // Subtle trailing wet streak above sliding drop
                if (f.Y < 0.0f && Hlsl.Abs(d.X) < r * 0.32f)
                {
                    float trailFade = Hlsl.Saturate(1.0f + f.Y * 2.2f) * Hlsl.SmoothStep(r * 0.32f, 0.0f, Hlsl.Abs(d.X));
                    float ta = trailFade * 0.14f * intensity;
                    accum += new float4(new float3(0.88f, 0.94f, 1.0f) * ta, ta);
                }
            }
        }

        return Hlsl.Clamp(accum, 0.0f, 0.90f);
    }
}

/// <summary>
/// 5. 物理材质 PBR 法线凹凸与微高光着色器 (D2D1 Input0 = 1024px 无缝平铺高度纹理)
/// </summary>
[D2DInputCount(1)]
[D2DInputComplex(0)]
[D2DRequiresScenePosition]
[D2DShaderProfile(D2D1ShaderProfile.PixelShader50)]
[D2DGeneratedPixelShaderDescriptor]
internal readonly partial struct PbrMaterialReliefShader(
    float reliefStrength,
    float specularPower,
    float specularGain,
    float overallOpacity,
    int materialMode) : ID2D1PixelShader
{
    public float4 Execute()
    {
        float4 c = D2D.GetInput(0);
        float4 cx = D2D.SampleInputAtOffset(0, new float2(1.5f, 0.0f));
        float4 cy = D2D.SampleInputAtOffset(0, new float2(0.0f, 1.5f));

        // Convert premultiplied alpha + luma into signed height [-1, 1]
        float h0 = (c.R * 0.3f + c.G * 0.59f + c.B * 0.11f - 0.5f * c.A);
        float hx = (cx.R * 0.3f + cx.G * 0.59f + cx.B * 0.11f - 0.5f * cx.A);
        float hy = (cy.R * 0.3f + cy.G * 0.59f + cy.B * 0.11f - 0.5f * cy.A);

        float dx = (hx - h0) * reliefStrength;
        float dy = (hy - h0) * reliefStrength;
        float slope = Hlsl.Length(new float2(dx, dy));
        float bumpMask = Hlsl.Saturate(slope * 2.2f);
        float3 n = Hlsl.Normalize(new float3(-dx, -dy, 1.0f));

        // Studio key light from top-left
        float3 l = Hlsl.Normalize(new float3(-0.55f, -0.65f, 0.52f));
        float3 hVec = Hlsl.Normalize(l + new float3(0.0f, 0.0f, 1.0f));

        float diff = Hlsl.Dot(n, l) - 0.52f;
        float spec = Hlsl.Pow(Hlsl.Saturate(Hlsl.Dot(n, hVec)), specularPower) * specularGain * bumpMask;

        float3 litRgb = new float3(0.98f, 0.98f, 1.0f);
        float3 darkRgb = new float3(0.06f, 0.06f, 0.08f);
        if (materialMode == 1)
        {
            litRgb = new float3(1.0f, 0.94f, 0.84f);
            darkRgb = new float3(0.16f, 0.10f, 0.05f);
        }
        else if (materialMode == 2)
        {
            litRgb = new float3(0.92f, 0.96f, 1.0f);
            darkRgb = new float3(0.05f, 0.07f, 0.10f);
        }

        float highlight = Hlsl.Saturate(diff * 1.4f) * bumpMask + spec;
        float shadow = Hlsl.Saturate(-diff * 1.4f) * bumpMask;

        float reliefA = Hlsl.Clamp((highlight + shadow) * overallOpacity, 0.0f, 0.38f);
        float3 reliefPremul = (litRgb * highlight + darkRgb * shadow) * reliefA;

        // Combine subtle base grain with slope-masked PBR relief (zero fog on flat pixels)
        float outA = Hlsl.Clamp(Hlsl.Max(c.A * overallOpacity * 0.75f, reliefA), 0.0f, 0.44f);
        float3 outRgb = c.RGB * (overallOpacity * 0.75f) + reliefPremul * 0.65f;
        return new float4(Hlsl.Min(outRgb, outA), outA);
    }
}

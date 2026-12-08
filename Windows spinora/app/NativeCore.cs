using System.Runtime.InteropServices;

namespace SpinoraNative;

[ComImport]
[Guid("63aad0b8-7c24-40ff-85a8-640d944cc325")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ISwapChainPanelNative
{
    [PreserveSig]
    int SetSwapChain(IntPtr swapChain);
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct NativeGlassRenderRequest
{
    public int BackdropKind;
    public int SrcX;
    public int SrcY;
    public float CompScaleX;
    public float CompScaleY;
    public float RadiusPx;
    public float EdgePx;
    public float RefractPx;
    public float Dispersion;
    public float Blur;
    public float TintMix;
    public float TintR;
    public float TintG;
    public float TintB;
    public float Highlight;
    public float Shadow;
    public float InsetPx;
    public float Fade;
    public float RotateRad;
    public float ShapeL;
    public float ShapeT;
    public float ShapeR;
    public float ShapeB;
    public float RippleX;
    public float RippleY;
    public float RippleR;
    public float RippleA;
    public float WaveX;
    public float WaveW;
    public float WaveH;
    public float WaveY;
    public float FlowPhase;
    public float VelX;
    public float VelY;
    public int PartCount;
    public float MeltPx;
    public float PartMix;
    public fixed float PartRects[16];
    public fixed float PartRadii[16];
}

internal static partial class NativeCore
{
    private const string DllName = "spinora_core.dll";

    // L0
    [LibraryImport(DllName, StringMarshalling = StringMarshalling.Utf8)]
    public static partial int spinora_l0_init(string? appDirUtf8);

    [LibraryImport(DllName)]
    public static partial IntPtr spinora_l0_get_version();

    [LibraryImport(DllName, StringMarshalling = StringMarshalling.Utf8)]
    public static partial void spinora_l0_log(string level, string source, string message);

    [LibraryImport(DllName)]
    public static partial IntPtr spinora_l0_load_config_json();

    [LibraryImport(DllName, StringMarshalling = StringMarshalling.Utf8)]
    public static partial int spinora_l0_save_config_json(string jsonUtf8);

    [LibraryImport(DllName)]
    public static partial void spinora_l0_free_string(IntPtr ptr);

    // L1
    [LibraryImport(DllName)]
    public static partial int spinora_l1_start_oauth_listener(ushort port);

    [LibraryImport(DllName)]
    public static partial IntPtr spinora_l1_smtc_query_json(IntPtr cmdUtf8, IntPtr preferredAppUtf8);

    [LibraryImport(DllName, StringMarshalling = StringMarshalling.Utf8)]
    public static partial IntPtr spinora_l1_smtc_query_json(string? cmdUtf8, string? preferredAppUtf8);

    [LibraryImport(DllName)]
    public static partial IntPtr spinora_l1_smtc_list_sessions_json();

    [LibraryImport(DllName, StringMarshalling = StringMarshalling.Utf8)]
    public static partial IntPtr spinora_l1_fetch_lyrics_json(string title, string artist);

    [LibraryImport(DllName, StringMarshalling = StringMarshalling.Utf8)]
    public static partial IntPtr spinora_l1_fetch_lyrics_v2_json(
        string title,
        string artist,
        string album,
        long durationMs,
        [MarshalAs(UnmanagedType.I1)] bool allowMachineTranslate);

    [LibraryImport(DllName, StringMarshalling = StringMarshalling.Utf8)]
    public static partial IntPtr spinora_l1_resolve_motion_cover_json(string title, string artist, string album, string sourcePref);

    [LibraryImport(DllName, StringMarshalling = StringMarshalling.Utf8)]
    public static partial IntPtr spinora_l1_resolve_mv_json(string title, string artist, [MarshalAs(UnmanagedType.I1)] bool forceRefresh);

    [LibraryImport(DllName, StringMarshalling = StringMarshalling.Utf8)]
    public static partial IntPtr spinora_l1_to_simplified_chinese(string text);

    // L2
    [LibraryImport(DllName)]
    public static partial int spinora_l2_init_dx12();

    [LibraryImport(DllName)]
    public static partial IntPtr spinora_l2_get_adapter_name();

    [LibraryImport(DllName)]
    public static partial int spinora_l2_attach_swap_chain_panel(IntPtr panelNativePtr, uint width, uint height);

    [LibraryImport(DllName)]
    public static partial int spinora_l2_resize(uint width, uint height);

    [LibraryImport(DllName)]
    public static partial void spinora_l2_set_power_state(
        [MarshalAs(UnmanagedType.I1)] bool isPlaying,
        [MarshalAs(UnmanagedType.I1)] bool isMinimized,
        uint activeAnimations);

    // L3
    [LibraryImport(DllName)]
    public static partial int spinora_l3_init_scene(uint width, uint height);

    [LibraryImport(DllName)]
    public static partial int spinora_l3_set_carrier(uint mode);

    [LibraryImport(DllName)]
    public static partial void spinora_l3_set_playing([MarshalAs(UnmanagedType.I1)] bool isPlaying);

    [LibraryImport(DllName)]
    public static partial void spinora_l3_pointer_drag(float dx, float dy);

    [LibraryImport(DllName)]
    public static partial void spinora_l3_pointer_wheel(float delta);

    [LibraryImport(DllName)]
    public static partial void spinora_l3_set_stage_viewport(float ndcX, float ndcY, float stageScale);

    [LibraryImport(DllName)]
    public static partial void spinora_l3_set_card_layout(float cardWorldX, float cardWorldY, float cardWorldW, float clearWorldH);

    [LibraryImport(DllName)]
    public static unsafe partial void spinora_l3_set_cassette_back_rgba(byte* rgbaPtr, uint width, uint height);

    [LibraryImport(DllName)]
    public static partial void spinora_l3_toggle_open();

    [LibraryImport(DllName)]
    public static partial void spinora_l3_reset_view();

    [LibraryImport(DllName)]
    public static partial int spinora_l3_pointer_event(
        int eventKind,
        uint pointerId,
        float normX,
        float normY,
        float pixelDx,
        float pixelDy,
        int buttonFlags);

    [LibraryImport(DllName, StringMarshalling = StringMarshalling.Utf8)]
    public static partial void spinora_l3_update_cd_back_inlay(
        string title,
        string artist,
        string album,
        string line1,
        string line2);

    [LibraryImport(DllName, StringMarshalling = StringMarshalling.Utf8)]
    public static partial void spinora_l3_set_laser_engraving(string text);

    [LibraryImport(DllName, StringMarshalling = StringMarshalling.Utf8)]
    public static partial void spinora_l3_trigger_disc_swap_ceremony(string trackKey);

    [LibraryImport(DllName)]
    public static unsafe partial IntPtr spinora_l3_set_artwork_rgba(byte* rgbaPtr, uint width, uint height);

    [LibraryImport(DllName)]
    public static partial IntPtr spinora_l3_get_palette_json();

    [LibraryImport(DllName)]
    public static partial int spinora_l3_render_frame(float dtSecs);

    [LibraryImport(DllName)]
    public static unsafe partial int spinora_l3_render_stage_bgra(uint width, uint height, float dtSecs, byte* outBgraPtr);

    // L6
    [LibraryImport(DllName)]
    public static partial IntPtr spinora_l6_gift_random_json();

    [LibraryImport(DllName, StringMarshalling = StringMarshalling.Utf8)]
    public static partial IntPtr spinora_l6_gift_lookup_json(string idUtf8);

    [LibraryImport(DllName, StringMarshalling = StringMarshalling.Utf8)]
    public static partial IntPtr spinora_l6_gift_echo_json(string giftIdUtf8, string msgUtf8, string emailUtf8);

    [LibraryImport(DllName, StringMarshalling = StringMarshalling.Utf8)]
    public static partial IntPtr spinora_l6_gift_seal_json(string jsonUtf8);

    [LibraryImport(DllName, StringMarshalling = StringMarshalling.Utf8)]
    public static partial int spinora_l6_export_4k_card_png(string pathUtf8);

    [LibraryImport(DllName, StringMarshalling = StringMarshalling.Utf8)]
    public static partial IntPtr spinora_l1_webdav_request_json(
        string methodUtf8, string urlUtf8, string userUtf8, string passUtf8, string? bodyUtf8);

    [LibraryImport(DllName)]
    public static partial IntPtr spinora_l1_check_update_json();

    [LibraryImport(DllName, StringMarshalling = StringMarshalling.Utf8)]
    public static partial IntPtr spinora_l1_install_update_json(string urlUtf8, string versionUtf8, string sha256Utf8);

    // Atrium Liquid Glass Native D3D11 + HLSL Engine (L2)
    [LibraryImport(DllName)]
    public static partial int spinora_glass_init();

    [LibraryImport(DllName)]
    public static partial int spinora_glass_set_capture_exclusion(IntPtr hwnd, int mode);

    [LibraryImport(DllName)]
    public static partial uint spinora_glass_create_surface(
        IntPtr sisUnknownPtr,
        uint width,
        uint height,
        [MarshalAs(UnmanagedType.I1)] bool alignedBackdrop);

    [LibraryImport(DllName)]
    public static partial int spinora_glass_resize_surface(
        uint surfaceId,
        IntPtr sisUnknownPtr,
        uint width,
        uint height);

    [LibraryImport(DllName)]
    public static partial void spinora_glass_destroy_surface(uint surfaceId);

    [LibraryImport(DllName)]
    public static unsafe partial int spinora_glass_render_surface(uint surfaceId, NativeGlassRenderRequest* reqPtr);

    [LibraryImport(DllName)]
    public static unsafe partial int spinora_glass_query_ink(
        uint surfaceId,
        float x0,
        float y0,
        float x1,
        float y1,
        float* outLumaPtr);

    [LibraryImport(DllName)]
    public static partial void spinora_glass_update_scene_state(
        uint winW,
        uint winH,
        uint mode,
        [MarshalAs(UnmanagedType.I1)] bool stageVisible,
        float stageX,
        float stageY,
        float stageW,
        float stageH,
        uint stop1Rgba,
        uint stop2Rgba,
        uint stop3Rgba,
        uint orb1Rgba,
        uint orb2Rgba);

    [LibraryImport(DllName)]
    public static unsafe partial void spinora_glass_upload_unified_cover_bgra(byte* bgraPtr, uint width, uint height);

    [LibraryImport(DllName)]
    public static unsafe partial void spinora_glass_upload_motion_video_bgra(
        byte* bgraPtr,
        uint width,
        uint height,
        float widthFrac,
        float aspect,
        float alpha);

    [LibraryImport(DllName)]
    public static unsafe partial void spinora_glass_upload_ambient_backdrop_bgra(byte* bgraPtr, uint width, uint height);

    [LibraryImport(DllName)]
    public static unsafe partial void spinora_glass_upload_overlay_snapshot_bgra(
        byte* bgraPtr,
        float x,
        float y,
        uint width,
        uint height);

    public static string ConsumeUtf8(IntPtr ptr)
    {
        if (ptr == IntPtr.Zero) return string.Empty;
        try
        {
            return Marshal.PtrToStringUTF8(ptr) ?? string.Empty;
        }
        finally
        {
            spinora_l0_free_string(ptr);
        }
    }
}

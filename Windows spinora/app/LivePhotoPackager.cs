using System.Buffers.Binary;
using System.Text;

namespace SpinoraNative;

/// <summary>
/// Pure-C# Apple Live Photo packager.
/// Pairs a JPEG still frame (with Apple MakerNote 0x0011 ContentIdentifier UUID in EXIF APP1)
/// and an H.264 QuickTime .mov (with mdta com.apple.quicktime.content.identifier = same UUID)
/// so iOS / macOS / Xiaohongshu / WeChat recognize the pair natively as a Live Photo.
/// </summary>
public static class LivePhotoPackager
{
    public static void WriteLivePhotoJpegWithUuid(byte[] rawJpegBytes, string outJpgPath, string contentUuid, byte[]? motionMp4Bytes = null)
    {
        if (rawJpegBytes.Length < 4 || rawJpegBytes[0] != 0xFF || rawJpegBytes[1] != 0xD8)
        {
            File.WriteAllBytes(outJpgPath, rawJpegBytes);
            return;
        }

        byte[] app1 = BuildAppleExifApp1Segment(contentUuid);
        byte[]? xmpApp1 = motionMp4Bytes is { Length: > 0 }
            ? BuildAndroidMotionPhotoXmpApp1Segment(motionMp4Bytes.Length)
            : null;

        using var ms = new MemoryStream(rawJpegBytes.Length + app1.Length + (xmpApp1?.Length ?? 0) + (motionMp4Bytes?.Length ?? 0));
        ms.Write(rawJpegBytes, 0, 2); // SOI (FF D8)
        ms.Write(app1, 0, app1.Length);
        if (xmpApp1 != null) ms.Write(xmpApp1, 0, xmpApp1.Length);

        // Copy remaining segments, skipping any pre-existing APP1 EXIF to avoid duplicate EXIF blocks
        int pos = 2;
        while (pos + 1 < rawJpegBytes.Length)
        {
            if (rawJpegBytes[pos] != 0xFF)
            {
                ms.Write(rawJpegBytes, pos, rawJpegBytes.Length - pos);
                break;
            }
            byte marker = rawJpegBytes[pos + 1];
            if (marker == 0xDA || marker == 0xD9) // SOS or EOI -> write rest verbatim
            {
                ms.Write(rawJpegBytes, pos, rawJpegBytes.Length - pos);
                break;
            }
            if (marker == 0x00 || (marker >= 0xD0 && marker <= 0xD7))
            {
                ms.Write(rawJpegBytes, pos, 2);
                pos += 2;
                continue;
            }
            if (pos + 3 >= rawJpegBytes.Length)
            {
                ms.Write(rawJpegBytes, pos, rawJpegBytes.Length - pos);
                break;
            }
            int segLen = (rawJpegBytes[pos + 2] << 8) | rawJpegBytes[pos + 3];
            int totalSegLen = 2 + segLen;
            if (pos + totalSegLen > rawJpegBytes.Length || segLen < 2)
            {
                ms.Write(rawJpegBytes, pos, rawJpegBytes.Length - pos);
                break;
            }

            bool isExifApp1 = marker == 0xE1 && segLen >= 8 &&
                              rawJpegBytes[pos + 4] == (byte)'E' &&
                              rawJpegBytes[pos + 5] == (byte)'x' &&
                              rawJpegBytes[pos + 6] == (byte)'i' &&
                              rawJpegBytes[pos + 7] == (byte)'f';
            if (!isExifApp1)
            {
                ms.Write(rawJpegBytes, pos, totalSegLen);
            }
            pos += totalSegLen;
        }

        if (motionMp4Bytes is { Length: > 0 })
        {
            ms.Write(motionMp4Bytes, 0, motionMp4Bytes.Length);
        }

        File.WriteAllBytes(outJpgPath, ms.ToArray());
    }

    private static byte[] BuildAndroidMotionPhotoXmpApp1Segment(int mp4Length)
    {
        string xmpXml =
            "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\">" +
            "<rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\">" +
            "<rdf:Description rdf:about=\"\" " +
            "xmlns:GCamera=\"http://ns.google.com/photos/1.0/camera/\" " +
            "xmlns:Container=\"http://ns.google.com/photos/1.0/container/\" " +
            "xmlns:Item=\"http://ns.google.com/photos/1.0/container/item/\" " +
            "GCamera:MotionPhoto=\"1\" " +
            "GCamera:MotionPhotoVersion=\"1\" " +
            "GCamera:MotionPhotoPresentationTimestampUs=\"0\" " +
            "GCamera:MicroVideo=\"1\" " +
            "GCamera:MicroVideoVersion=\"1\" " +
            $"GCamera:MicroVideoOffset=\"{mp4Length}\" " +
            "GCamera:MicroVideoPresentationTimestampUs=\"0\">" +
            "<Container:Directory><rdf:Seq>" +
            "<rdf:li rdf:parseType=\"Resource\"><Container:Item Item:Semantic=\"Primary\" Item:Mime=\"image/jpeg\"/></rdf:li>" +
            $"<rdf:li rdf:parseType=\"Resource\"><Container:Item Item:Semantic=\"MotionPhoto\" Item:Mime=\"video/mp4\" Item:Length=\"{mp4Length}\"/></rdf:li>" +
            "</rdf:Seq></Container:Directory>" +
            "</rdf:Description></rdf:RDF></x:xmpmeta>";

        byte[] ns = Encoding.ASCII.GetBytes("http://ns.adobe.com/xap/1.0/\0");
        byte[] body = Encoding.UTF8.GetBytes(xmpXml);
        int segBodyLen = 2 + ns.Length + body.Length;
        byte[] app1 = new byte[2 + segBodyLen];
        app1[0] = 0xFF;
        app1[1] = 0xE1;
        BinaryPrimitives.WriteUInt16BigEndian(app1.AsSpan(2, 2), (ushort)segBodyLen);
        Buffer.BlockCopy(ns, 0, app1, 4, ns.Length);
        Buffer.BlockCopy(body, 0, app1, 4 + ns.Length, body.Length);
        return app1;
    }

    private static byte[] BuildAppleExifApp1Segment(string uuid)
    {
        // Build Big-Endian TIFF with IFD0 -> ExifIFD -> MakerNote (Apple IOS, tag 0x0011 = ContentIdentifier)
        byte[] uuidBytes = Encoding.ASCII.GetBytes(uuid + "\0");
        byte[] makerHeader = Encoding.ASCII.GetBytes("Apple iOS\0\0\x01MM\0\x00"); // 16-byte Apple MakerNote header
        // Apple MakerNote IFD (big-endian, offsets relative to MakerNote start + 14? Standard uses offsets from TIFF inside MakerNote or inline)
        // Minimal Apple MakerNote IFD: 1 entry (Tag 0x0011, ASCII, count = uuidBytes.Length)
        int makerIfdStart = makerHeader.Length; // 16
        int makerDataOffset = makerIfdStart + 2 + 12 + 4; // 34
        byte[] makerNote = new byte[makerDataOffset + uuidBytes.Length];
        Buffer.BlockCopy(makerHeader, 0, makerNote, 0, makerHeader.Length);
        BinaryPrimitives.WriteUInt16BigEndian(makerNote.AsSpan(makerIfdStart, 2), 1); // 1 entry
        BinaryPrimitives.WriteUInt16BigEndian(makerNote.AsSpan(makerIfdStart + 2, 2), 0x0011); // Tag ContentIdentifier
        BinaryPrimitives.WriteUInt16BigEndian(makerNote.AsSpan(makerIfdStart + 4, 2), 2); // ASCII
        BinaryPrimitives.WriteUInt32BigEndian(makerNote.AsSpan(makerIfdStart + 6, 4), (uint)uuidBytes.Length);
        BinaryPrimitives.WriteUInt32BigEndian(makerNote.AsSpan(makerIfdStart + 10, 4), (uint)makerDataOffset);
        BinaryPrimitives.WriteUInt32BigEndian(makerNote.AsSpan(makerIfdStart + 14, 4), 0); // next IFD = 0
        Buffer.BlockCopy(uuidBytes, 0, makerNote, makerDataOffset, uuidBytes.Length);

        // TIFF header (8 bytes): "MM\0*" + offset to IFD0 (8)
        int ifd0Offset = 8;
        int exifIfdOffset = ifd0Offset + 2 + 12 + 4; // 26 (IFD0 has 1 entry: ExifIFDPointer 0x8769)
        int makerNoteOffset = exifIfdOffset + 2 + 12 + 4; // 44 (ExifIFD has 1 entry: MakerNote 0x927C)
        int tiffLen = makerNoteOffset + makerNote.Length;

        byte[] tiff = new byte[tiffLen];
        tiff[0] = (byte)'M'; tiff[1] = (byte)'M';
        BinaryPrimitives.WriteUInt16BigEndian(tiff.AsSpan(2, 2), 42);
        BinaryPrimitives.WriteUInt32BigEndian(tiff.AsSpan(4, 4), (uint)ifd0Offset);

        // IFD0: 1 entry (0x8769 ExifIFDPointer, LONG, 1, exifIfdOffset)
        BinaryPrimitives.WriteUInt16BigEndian(tiff.AsSpan(ifd0Offset, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(tiff.AsSpan(ifd0Offset + 2, 2), 0x8769);
        BinaryPrimitives.WriteUInt16BigEndian(tiff.AsSpan(ifd0Offset + 4, 2), 4); // LONG
        BinaryPrimitives.WriteUInt32BigEndian(tiff.AsSpan(ifd0Offset + 6, 4), 1);
        BinaryPrimitives.WriteUInt32BigEndian(tiff.AsSpan(ifd0Offset + 10, 4), (uint)exifIfdOffset);
        BinaryPrimitives.WriteUInt32BigEndian(tiff.AsSpan(ifd0Offset + 14, 4), 0);

        // ExifIFD: 1 entry (0x927C MakerNote, UNDEFINED, makerNote.Length, makerNoteOffset)
        BinaryPrimitives.WriteUInt16BigEndian(tiff.AsSpan(exifIfdOffset, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(tiff.AsSpan(exifIfdOffset + 2, 2), 0x927C);
        BinaryPrimitives.WriteUInt16BigEndian(tiff.AsSpan(exifIfdOffset + 4, 2), 7); // UNDEFINED
        BinaryPrimitives.WriteUInt32BigEndian(tiff.AsSpan(exifIfdOffset + 6, 4), (uint)makerNote.Length);
        BinaryPrimitives.WriteUInt32BigEndian(tiff.AsSpan(exifIfdOffset + 10, 4), (uint)makerNoteOffset);
        BinaryPrimitives.WriteUInt32BigEndian(tiff.AsSpan(exifIfdOffset + 14, 4), 0);

        Buffer.BlockCopy(makerNote, 0, tiff, makerNoteOffset, makerNote.Length);

        byte[] exifHeader = Encoding.ASCII.GetBytes("Exif\0\0");
        int segBodyLen = 2 + exifHeader.Length + tiff.Length;
        byte[] app1 = new byte[2 + segBodyLen];
        app1[0] = 0xFF;
        app1[1] = 0xE1;
        BinaryPrimitives.WriteUInt16BigEndian(app1.AsSpan(2, 2), (ushort)segBodyLen);
        Buffer.BlockCopy(exifHeader, 0, app1, 4, exifHeader.Length);
        Buffer.BlockCopy(tiff, 0, app1, 4 + exifHeader.Length, tiff.Length);
        return app1;
    }

    /// <summary>
    /// Converts a standard H.264 MP4 file into a QuickTime .mov containing the Apple Live Photo
    /// mdta metadata box (`com.apple.quicktime.content.identifier` = contentUuid), adjusting stco/co64 offsets cleanly.
    /// </summary>
    public static void ConvertMp4ToLivePhotoMov(string srcMp4Path, string dstMovPath, string contentUuid)
    {
        string? dstDir = Path.GetDirectoryName(dstMovPath);
        if (!string.IsNullOrWhiteSpace(dstDir)) Directory.CreateDirectory(dstDir);
        byte[] src = File.ReadAllBytes(srcMp4Path);
        var topBoxes = ParseBoxes(src, 0, src.Length);

        byte[] qtFtyp = MakeBox("ftyp", BuildQtFtypPayload());
        byte[] qtMeta = BuildAppleQuickTimeMetaBox(contentUuid);

        // Reassemble with qtFtyp first, keeping mdat untouched, and placing meta inside moov (at end of moov).
        // Compute exact byte shift for mdat so stco / co64 chunk offsets remain 100% accurate.
        var mdatBox = topBoxes.FirstOrDefault(b => b.Type == "mdat");
        var moovBox = topBoxes.FirstOrDefault(b => b.Type == "moov");
        if (mdatBox.Length < 8 || moovBox.Length < 16 || moovBox.Offset + moovBox.Length > src.Length)
        {
            File.Copy(srcMp4Path, dstMovPath, overwrite: true);
            return;
        }

        byte[] origMoovPayload = new byte[moovBox.Length - 8];
        Buffer.BlockCopy(src, moovBox.Offset + 8, origMoovPayload, 0, origMoovPayload.Length);

        // Strip any existing 'meta' child in moov and append our clean Apple mdta 'meta' box
        var moovChildren = ParseBoxes(origMoovPayload, 0, origMoovPayload.Length)
            .Where(c => c.Type != "meta")
            .ToList();

        using var moovBodyStream = new MemoryStream();
        foreach (var child in moovChildren)
        {
            moovBodyStream.Write(origMoovPayload, child.Offset, child.Length);
        }
        moovBodyStream.Write(qtMeta, 0, qtMeta.Length);
        byte[] newMoov = MakeBox("moov", moovBodyStream.ToArray());

        bool moovBeforeMdat = moovBox.Offset < mdatBox.Offset;
        int origFtypLen = topBoxes.FirstOrDefault(b => b.Type == "ftyp").Length;
        int mdatOffsetDelta = qtFtyp.Length - origFtypLen + (moovBeforeMdat ? (newMoov.Length - moovBox.Length) : 0);

        if (mdatOffsetDelta != 0)
        {
            AdjustChunkOffsetsInPlace(newMoov, 8, newMoov.Length, mdatOffsetDelta);
        }

        using var outFs = File.Create(dstMovPath);
        outFs.Write(qtFtyp, 0, qtFtyp.Length);
        foreach (var b in topBoxes)
        {
            if (b.Type == "ftyp") continue;
            if (b.Type == "moov")
            {
                outFs.Write(newMoov, 0, newMoov.Length);
            }
            else
            {
                outFs.Write(src, b.Offset, b.Length);
            }
        }
    }

    private readonly record struct BoxSpan(string Type, int Offset, int Length);

    private static List<BoxSpan> ParseBoxes(byte[] data, int start, int end)
    {
        var list = new List<BoxSpan>();
        int pos = start;
        while (pos + 8 <= end)
        {
            uint size32 = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(pos, 4));
            string type = Encoding.ASCII.GetString(data, pos + 4, 4);
            long boxSize;
            if (size32 == 0)
            {
                boxSize = end - pos;
            }
            else if (size32 == 1)
            {
                if (pos + 16 > end) break;
                ulong large = BinaryPrimitives.ReadUInt64BigEndian(data.AsSpan(pos + 8, 8));
                if (large < 16 || large > (ulong)(end - pos)) break;
                boxSize = (long)large;
            }
            else
            {
                if (size32 < 8 || pos + (long)size32 > end) break;
                boxSize = size32;
            }
            list.Add(new BoxSpan(type, pos, (int)boxSize));
            pos += (int)boxSize;
        }
        return list;
    }

    private static void AdjustChunkOffsetsInPlace(byte[] buf, int start, int end, int delta)
    {
        foreach (var box in ParseBoxes(buf, start, end))
        {
            if (box.Type is "trak" or "mdia" or "minf" or "stbl")
            {
                AdjustChunkOffsetsInPlace(buf, box.Offset + 8, box.Offset + box.Length, delta);
            }
            else if (box.Type == "stco" && box.Length >= 16)
            {
                uint count = BinaryPrimitives.ReadUInt32BigEndian(buf.AsSpan(box.Offset + 12, 4));
                int tableStart = box.Offset + 16;
                for (int i = 0; i < count && tableStart + (i + 1) * 4 <= box.Offset + box.Length; i++)
                {
                    int off = tableStart + i * 4;
                    long v = BinaryPrimitives.ReadUInt32BigEndian(buf.AsSpan(off, 4)) + delta;
                    BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(off, 4), (uint)Math.Max(0, v));
                }
            }
            else if (box.Type == "co64" && box.Length >= 16)
            {
                uint count = BinaryPrimitives.ReadUInt32BigEndian(buf.AsSpan(box.Offset + 12, 4));
                int tableStart = box.Offset + 16;
                for (int i = 0; i < count && tableStart + (i + 1) * 8 <= box.Offset + box.Length; i++)
                {
                    int off = tableStart + i * 8;
                    long v = (long)BinaryPrimitives.ReadUInt64BigEndian(buf.AsSpan(off, 8)) + delta;
                    BinaryPrimitives.WriteUInt64BigEndian(buf.AsSpan(off, 8), (ulong)Math.Max(0, v));
                }
            }
        }
    }

    private static byte[] BuildQtFtypPayload()
    {
        using var ms = new MemoryStream();
        ms.Write(Encoding.ASCII.GetBytes("qt  "));
        Span<byte> ver = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(ver, 0x20050300);
        ms.Write(ver);
        ms.Write(Encoding.ASCII.GetBytes("qt  "));
        return ms.ToArray();
    }

    private static byte[] BuildAppleQuickTimeMetaBox(string contentUuid)
    {
        // QuickTime 'meta' box (no version/flags header in classic QuickTime moov/meta!)
        // Contains: hdlr ("mdta"), keys ("com.apple.quicktime.content.identifier"), ilst (index 1 -> data UTF-8 UUID)
        byte[] hdlrPayload = new byte[24];
        // version(4)=0, component_type(4)=0, component_subtype="mdta" at offset 8
        Encoding.ASCII.GetBytes("mdta").CopyTo(hdlrPayload, 8);
        byte[] hdlrBox = MakeBox("hdlr", hdlrPayload);

        byte[] keyName = Encoding.ASCII.GetBytes("com.apple.quicktime.content.identifier");
        byte[] keysPayload = new byte[8 + 8 + keyName.Length];
        // version+flags = 0, entry_count = 1
        BinaryPrimitives.WriteUInt32BigEndian(keysPayload.AsSpan(4, 4), 1);
        BinaryPrimitives.WriteUInt32BigEndian(keysPayload.AsSpan(8, 4), (uint)(8 + keyName.Length));
        Encoding.ASCII.GetBytes("mdta").CopyTo(keysPayload, 12);
        Buffer.BlockCopy(keyName, 0, keysPayload, 16, keyName.Length);
        byte[] keysBox = MakeBox("keys", keysPayload);

        byte[] uuidUtf8 = Encoding.UTF8.GetBytes(contentUuid);
        byte[] dataPayload = new byte[8 + uuidUtf8.Length];
        // type indicator = 1 (UTF-8) at bytes 0..3, locale = 0 at bytes 4..7
        BinaryPrimitives.WriteUInt32BigEndian(dataPayload.AsSpan(0, 4), 1);
        Buffer.BlockCopy(uuidUtf8, 0, dataPayload, 8, uuidUtf8.Length);
        byte[] dataBox = MakeBox("data", dataPayload);

        // Item key box in ilst has 4-byte type = 1-based key index (0x00000001)
        byte[] itemBox = new byte[8 + dataBox.Length];
        BinaryPrimitives.WriteUInt32BigEndian(itemBox.AsSpan(0, 4), (uint)itemBox.Length);
        BinaryPrimitives.WriteUInt32BigEndian(itemBox.AsSpan(4, 4), 1);
        Buffer.BlockCopy(dataBox, 0, itemBox, 8, dataBox.Length);
        byte[] ilstBox = MakeBox("ilst", itemBox);

        using var metaBody = new MemoryStream();
        metaBody.Write(hdlrBox, 0, hdlrBox.Length);
        metaBody.Write(keysBox, 0, keysBox.Length);
        metaBody.Write(ilstBox, 0, ilstBox.Length);
        return MakeBox("meta", metaBody.ToArray());
    }

    private static byte[] MakeBox(string type, byte[] payload)
    {
        byte[] box = new byte[8 + payload.Length];
        BinaryPrimitives.WriteUInt32BigEndian(box.AsSpan(0, 4), (uint)box.Length);
        Encoding.ASCII.GetBytes(type, 0, 4, box, 4);
        Buffer.BlockCopy(payload, 0, box, 8, payload.Length);
        return box;
    }
}

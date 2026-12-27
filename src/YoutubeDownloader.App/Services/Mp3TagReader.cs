using System;
using System.IO;
using System.Text;

namespace YoutubeDownloader.App.Services;

public sealed record Mp3Tags(
    string? Title,
    string? Artist,
    string? Album,
    string? Year = null,
    string? Genre = null,
    string? TrackNumber = null,
    int BitrateKbps = 0,
    int SampleRateHz = 0,
    int Channels = 0,
    double DurationSeconds = 0);

/// <summary>
/// Dependency-free MP3 reader: ID3v2.2/2.3/2.4 tags (title, artist, album, year, genre, track),
/// an ID3v1 fallback, and the first MPEG audio frame's bitrate/sample rate/channel mode.
/// Any problem simply yields empty metadata and never breaks folder scanning.
/// </summary>
public static class Mp3TagReader
{
    private readonly record struct AudioInfo(int BitrateKbps, int SampleRateHz, int Channels, double DurationSeconds);

    public static Mp3Tags Read(string path)
    {
        var audio = new AudioInfo();
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var header = new byte[10];
            if (stream.Read(header, 0, 10) == 10 && header[0] == 'I' && header[1] == 'D' && header[2] == '3')
            {
                var version = header[3];
                if (version is 2 or 3 or 4)
                {
                    var declaredSize = ((header[6] & 0x7F) << 21) | ((header[7] & 0x7F) << 14) | ((header[8] & 0x7F) << 7) | (header[9] & 0x7F);
                    var readSize = Math.Min(declaredSize, 2 * 1024 * 1024);
                    var tag = new byte[readSize];
                    var read = 0;
                    while (read < readSize)
                    {
                        var chunk = stream.Read(tag, read, readSize - read);
                        if (chunk <= 0)
                        {
                            break;
                        }

                        read += chunk;
                    }

                    audio = ReadAudioInfo(stream, 10L + declaredSize);
                    var parsed = ParseId3v2(tag, version) with
                    {
                        BitrateKbps = audio.BitrateKbps,
                        SampleRateHz = audio.SampleRateHz,
                        Channels = audio.Channels,
                        DurationSeconds = audio.DurationSeconds,
                    };
                    if (!string.IsNullOrWhiteSpace(parsed.Title) || !string.IsNullOrWhiteSpace(parsed.Artist) || !string.IsNullOrWhiteSpace(parsed.Album))
                    {
                        return parsed;
                    }
                }
            }

            if (stream.Length >= 128)
            {
                stream.Seek(-128, SeekOrigin.End);
                var tail = new byte[128];
                if (stream.Read(tail, 0, 128) == 128 && tail[0] == 'T' && tail[1] == 'A' && tail[2] == 'G')
                {
                    return new Mp3Tags(
                        DecodeId3v1(tail, 3),
                        DecodeId3v1(tail, 33),
                        DecodeId3v1(tail, 63),
                        BitrateKbps: audio.BitrateKbps,
                        SampleRateHz: audio.SampleRateHz,
                        Channels: audio.Channels,
                        DurationSeconds: audio.DurationSeconds);
                }
            }

            return new Mp3Tags(null, null, null, BitrateKbps: audio.BitrateKbps, SampleRateHz: audio.SampleRateHz, Channels: audio.Channels, DurationSeconds: audio.DurationSeconds);
        }
        catch
        {
            return new Mp3Tags(null, null, null, BitrateKbps: audio.BitrateKbps, SampleRateHz: audio.SampleRateHz, Channels: audio.Channels, DurationSeconds: audio.DurationSeconds);
        }
    }

    private static Mp3Tags ParseId3v2(byte[] tag, int version)
    {
        string? title = null;
        string? artist = null;
        string? album = null;
        string? year = null;
        string? genre = null;
        string? track = null;
        var offset = 0;
        while (offset + 6 <= tag.Length)
        {
            string id = version == 2
                ? Encoding.ASCII.GetString(tag, offset, 3)
                : Encoding.ASCII.GetString(tag, offset, 4);

            if (id.Length == 0 || id[0] == '\0')
            {
                break;
            }

            int size;
            int headerSize;
            if (version == 2)
            {
                size = (tag[offset + 3] << 16) | (tag[offset + 4] << 8) | tag[offset + 5];
                headerSize = 6;
            }
            else
            {
                if (offset + 10 > tag.Length)
                {
                    break;
                }

                size = version == 4
                    ? ((tag[offset + 4] & 0x7F) << 21) | ((tag[offset + 5] & 0x7F) << 14) | ((tag[offset + 6] & 0x7F) << 7) | (tag[offset + 7] & 0x7F)
                    : (tag[offset + 4] << 24) | (tag[offset + 5] << 16) | (tag[offset + 6] << 8) | tag[offset + 7];
                headerSize = 10;
            }

            if (size <= 0 || offset + headerSize + size > tag.Length)
            {
                break;
            }

            var text = DecodeText(tag, offset + headerSize, size);
            switch (id)
            {
                case "TIT2":
                case "TT2":
                    title = text;
                    break;
                case "TPE1":
                case "TP1":
                    artist = text;
                    break;
                case "TALB":
                case "TAL":
                    album = text;
                    break;
                case "TYER":
                case "TDRC":
                case "TYE":
                    year = text;
                    break;
                case "TCON":
                case "TCO":
                    genre = text;
                    break;
                case "TRCK":
                case "TRK":
                    track = text;
                    break;
            }

            offset += headerSize + size;
        }

        return new Mp3Tags(title, artist, album, year, genre, track);
    }

    /// <summary>Scans up to 64 KiB after the ID3 tag for a valid MPEG audio frame header.</summary>
    private static AudioInfo ReadAudioInfo(FileStream stream, long startOffset)
    {
        try
        {
            var start = Math.Clamp(startOffset, 0, stream.Length);
            stream.Seek(start, SeekOrigin.Begin);
            var buffer = new byte[64 * 1024];
            var read = stream.Read(buffer, 0, buffer.Length);
            for (var i = 0; i + 3 < read; i++)
            {
                if (buffer[i] != 0xFF || (buffer[i + 1] & 0xE0) != 0xE0)
                {
                    continue;
                }

                int b1 = buffer[i + 1], b2 = buffer[i + 2], b3 = buffer[i + 3];
                var version = (b1 >> 3) & 0x03; // 3 = MPEG-1, 2 = MPEG-2, 0 = MPEG-2.5, 1 = reserved
                var layer = (b1 >> 1) & 0x03;   // 3 = Layer I, 2 = Layer II, 1 = Layer III
                if (version == 1 || layer == 0)
                {
                    continue;
                }

                var bitrateIndex = (b2 >> 4) & 0x0F;
                var sampleRateIndex = (b2 >> 2) & 0x03;
                if (bitrateIndex is 0 or 15 || sampleRateIndex == 3)
                {
                    continue;
                }

                int[] bitrates;
                int[] sampleRates;
                if (version == 3)
                {
                    bitrates = layer switch
                    {
                        3 => new[] { 0, 32, 64, 96, 128, 160, 192, 224, 256, 288, 320, 352, 384, 416, 448 },
                        2 => new[] { 0, 32, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 384 },
                        _ => new[] { 0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320 },
                    };
                    sampleRates = new[] { 44100, 48000, 32000 };
                }
                else
                {
                    bitrates = layer == 3
                        ? new[] { 0, 32, 48, 56, 64, 80, 96, 112, 128, 144, 160, 176, 192, 224, 256 }
                        : new[] { 0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160 };
                    sampleRates = version == 2 ? new[] { 22050, 24000, 16000 } : new[] { 11025, 12000, 8000 };
                }

                var channels = ((b3 >> 6) & 0x03) == 3 ? 1 : 2;
                return new AudioInfo(bitrates[bitrateIndex], sampleRates[sampleRateIndex], channels, EstimateDuration(stream, start, bitrates[bitrateIndex]));
            }
        }
        catch
        {
            // a damaged file just has no technical info
        }

        return new AudioInfo();
    }

    /// <summary>Duration for CBR MP3s from the audio byte count; good enough for playlist time labels.</summary>
    private static double EstimateDuration(FileStream stream, long audioStart, int bitrateKbps)
    {
        try
        {
            if (bitrateKbps <= 0)
            {
                return 0;
            }

            var audioBytes = Math.Max(0, stream.Length - audioStart);
            if (stream.Length >= 128)
            {
                stream.Seek(-128, SeekOrigin.End);
                var tail = new byte[3];
                if (stream.Read(tail, 0, 3) == 3 && tail[0] == 'T' && tail[1] == 'A' && tail[2] == 'G')
                {
                    audioBytes = Math.Max(0, audioBytes - 128);
                }
            }

            return audioBytes * 8.0 / (bitrateKbps * 1000.0);
        }
        catch
        {
            return 0;
        }
    }

    private static string? DecodeText(byte[] data, int offset, int length)
    {
        if (length <= 1)
        {
            return null;
        }

        Encoding encoding;
        var start = offset + 1;
        var count = length - 1;
        switch (data[offset])
        {
            case 1:
                encoding = Encoding.Unicode;
                break;
            case 2:
                encoding = Encoding.BigEndianUnicode;
                break;
            case 3:
                encoding = Encoding.UTF8;
                break;
            default:
                encoding = Encoding.Latin1;
                break;
        }

        var text = encoding.GetString(data, start, count).Trim('\0', ' ', '\uFEFF');
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }

    private static string? DecodeId3v1(byte[] tag, int offset)
    {
        var text = Encoding.Latin1.GetString(tag, offset, 30).Trim('\0', ' ');
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }
}

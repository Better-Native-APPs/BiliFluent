// Copyright (c) BiliFluent. All rights reserved.

using System.Text;
using BiliCopilot.UI.Controls.Danmaku;

namespace BiliFluent.Mpv.RelayCheck;

internal static partial class CpuCostSmoke
{
    private static string PrepareDanmaku(string directory, CaseResult row, DanmakuStorage storage)
    {
        const int InputCount = 10000;
        const double DistributionSeconds = 360;
        const int CommonCharacterCount = 3000;
        const int LevelOneCharacterCount = 3755;
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var encoding = Encoding.GetEncoding(936);
        var characters = new char[CommonCharacterCount];
        Span<byte> pair = stackalloc byte[2];
        for (var index = 0; index < characters.Length; index++)
        {
            var source = index * LevelOneCharacterCount / CommonCharacterCount;
            pair[0] = (byte)(0xB0 + (source / 94));
            pair[1] = (byte)(0xA1 + (source % 94));
            encoding.GetChars(pair, characters.AsSpan(index, 1));
        }

        var random = new Random(19792);
        var items = new MpvAssDanmakuItem[InputCount];
        for (var index = 0; index < items.Length; index++)
        {
            var text = new StringBuilder();
            var length = random.Next(4, 19);
            for (var character = 0; character < length; character++) text.Append(characters[random.Next(characters.Length)]);
            var mode = random.NextDouble();
            items[index] = new(random.NextDouble() * DistributionSeconds, mode < 0.85 ? 1 : mode < 0.925 ? 5 : 4,
                random.NextDouble() < 0.9 ? 22 : 18, text.ToString(), random.NextDouble() < 0.8 ? 0xFFFFFF : (uint)random.Next(0x1000000));
        }

        var style = new MpvAssDanmakuStyle("Microsoft YaHei UI", 1.2, true, 0.8, 1, 1, 1.2, true, true, true, true, Width, Height, 1);
        var ass = MpvAssDanmakuDocument.Build(items, style, 16d / 9, CancellationToken.None, out var eventCount);
        row.DanmakuInputCount = InputCount;
        row.DanmakuEventCount = eventCount;
        row.Environment["danmaku-seed"] = "19792";
        row.Environment["danmaku-distribution-seconds"] = "360";
        row.Environment["danmaku-storage"] = "Windows local temporary directory, matching the product renderer";
        File.WriteAllText(Path.Combine(directory, "danmaku.ass"), ass, new UTF8Encoding(true));
        File.WriteAllText(storage.File, ass, new UTF8Encoding(true));
        return storage.File;
    }

    private sealed class DanmakuStorage : IDisposable
    {
        private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("bf-cpucost-ass-");
        internal string File => Path.Combine(_directory.FullName, "danmaku.ass");
        public void Dispose() => _directory.Delete(true);
    }
}

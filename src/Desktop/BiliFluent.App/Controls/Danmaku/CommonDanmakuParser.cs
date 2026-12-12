// Copyright (c) Bili Copilot. All rights reserved.

using Richasy.BiliKernel.Models.Danmaku;
using Richasy.Danmaku.Enums;
using Richasy.Danmaku.Models;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Numerics;
using System.Text.Json;
using System.Text.RegularExpressions;
using Windows.UI;

namespace BiliCopilot.UI.Controls.Danmaku;

/// <summary>
/// BiliBili 弹幕解析器.
/// </summary>
public static partial class BilibiliDanmakuParser
{
    private const int MaxAdvancedPayloadLength = 16_384;
    private const int MaxMotionPathLength = 8_192;
    private const int MaxMotionPathPoints = 512;

    /// <summary>
    /// 从 protobuf 弹幕列表中获取弹幕.
    /// </summary>
    /// <returns>弹幕条目列表.</returns>
    public static List<DanmakuItem> GetDanmakuList(IEnumerable<DanmakuInformation> danmakuElems, bool mergeDuplicate, CancellationToken cancellationToken = default)
        => GetDanmakuList(danmakuElems, mergeDuplicate, DanmakuFilterPolicy.Empty, 0, cancellationToken);

    internal static List<DanmakuItem> GetDanmakuList(IEnumerable<DanmakuInformation> danmakuElems, bool mergeDuplicate, DanmakuFilterPolicy filter, int blockLevel, CancellationToken cancellationToken)
    {
        var list = new List<DanmakuItem>();
        var duplicatedDanmakuDict = new Dictionary<string, List<DuplicatedDanmakuItem>>();

        foreach (var danmakuElem in danmakuElems)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (DanmakuFilterPolicy.IsWeightBlocked(danmakuElem.Weight, blockLevel)) continue;
            var isAdvanced = danmakuElem.Mode == (int)DanmakuMode.Advanced;
            if (!isAdvanced && filter.IsBlocked(danmakuElem.Content, danmakuElem.SenderHash)) continue;
            var mode = DanmakuMode.Unknown;
            if (mergeDuplicate)
            {
                mode = (DanmakuMode)danmakuElem.Mode;
                if ((mode == DanmakuMode.Rolling || mode == DanmakuMode.Top || mode == DanmakuMode.Bottom) && danmakuElem.StartPosition >= 0)
                {
                    var startMs = (uint)(danmakuElem.StartPosition * 1000);

                    if (!duplicatedDanmakuDict.TryGetValue(danmakuElem.Content, out var duplicatedDanmakuList))
                    {
                        duplicatedDanmakuDict.Add(danmakuElem.Content, [new DuplicatedDanmakuItem() { StartMs = startMs, Count = 1 }]);
                    }
                    else
                    {
                        var merged = false;
                        foreach (var duplicatedDanmaku in duplicatedDanmakuList)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            if (Math.Abs((int)(startMs - duplicatedDanmaku.StartMs)) <= 20000) // Merge duplicate danmaku in timeframe of 20s
                            {
                                merged = true;
                                duplicatedDanmaku.Count++;
                                break;
                            }
                        }

                        if (merged)
                        {
                            continue;
                        }
                        else
                        {
                            duplicatedDanmakuList.Add(new DuplicatedDanmakuItem() { StartMs = startMs, Count = 1 });
                        }
                    }
                }
            }

            var item = ParseDanmakuItem(danmakuElem);
            if (item != null)
            {
                // Advanced danmaku text is decoded from its JSON presentation payload.
                if (isAdvanced && filter.IsBlocked(item.Text, danmakuElem.SenderHash)) continue;
                list.Add(item);
            }
            else
            {
                Debug.WriteLine($"Failed to create danmaku: {danmakuElem.Id}");
            }
        }

        if (duplicatedDanmakuDict.Count > 0)
        {
            foreach (var item in list)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (item.Mode == DanmakuMode.Rolling || item.Mode == DanmakuMode.Top || item.Mode == DanmakuMode.Bottom)
                {
                    if (duplicatedDanmakuDict.TryGetValue(item.Text, out var value))
                    {
                        foreach (var duplicatedDanmaku in value)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            if (duplicatedDanmaku.Count > 1 && item.StartMs == duplicatedDanmaku.StartMs)
                            {
                                item.Text = $"{item.Text}\u00D7{duplicatedDanmaku.Count}";
                                break;
                            }
                        }
                    }
                }
            }
        }

        BilibiliDanmakuSorter.Sort(list, cancellationToken);
        return list;
    }

    /// <summary>
    /// Return null if danmaku can't be parsed.
    /// </summary>
    private static DanmakuItem ParseDanmakuItem(DanmakuInformation danmakuElem)
    {
        try
        {
            var danmakuItem = new DanmakuItem()
            {
                Id = danmakuElem.Id,
                HasBorder = false,
                Text = danmakuElem.Content,
                TextColor = ParseColor(danmakuElem.Color),
            };

            var startMs = danmakuElem.StartPosition * 1000;
            if (startMs < 0)
            {
                startMs = 0;
            }

            danmakuItem.StartMs = (uint)startMs;

            danmakuItem.Mode = danmakuElem.Mode switch
            {
                1 => DanmakuMode.Rolling,
                4 => DanmakuMode.Bottom,
                5 => DanmakuMode.Top,
                6 => DanmakuMode.ReverseRolling,
                7 => DanmakuMode.Advanced,
                _ => DanmakuMode.Unknown,
            };

            var fontSize = danmakuElem.FontSize;
            switch (danmakuItem.Mode)
            {
                case DanmakuMode.Rolling:
                case DanmakuMode.Bottom:
                case DanmakuMode.Top:
                case DanmakuMode.ReverseRolling:
                    {
                        fontSize -= fontSize % 2 == 1 ? 3 : 2;
                        break;
                    }

                case DanmakuMode.Advanced:
                    {
                        fontSize += 4; // Experimental adjustment
                        break;
                    }
            }

            if (fontSize < 2)
            {
                fontSize = 2;
            }

            danmakuItem.BaseFontSize = fontSize;

            if (danmakuItem.Mode == DanmakuMode.Advanced)
            {
                if (danmakuElem.Content.Length > MaxAdvancedPayloadLength) return null;
                var content = danmakuElem.Content.Trim();
                if (!content.StartsWith("[") || !content.EndsWith("]"))
                {
                    return null;
                }

                danmakuItem.AllowDensityControl = false;

                string[] valueArray;
                try
                {
                    using var document = JsonDocument.Parse(content);
                    valueArray = new string[Math.Min(15, document.RootElement.GetArrayLength())];
                    var i = 0;
                    foreach (var value in document.RootElement.EnumerateArray())
                    {
                        if (i == valueArray.Length) break;
                        valueArray[i++] = value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : value.GetRawText();
                    }

                    if (valueArray.Length < 5)
                    {
                        return null;
                    }

                    danmakuItem.Text = WebUtility.HtmlDecode(valueArray[4]).Replace("/n", "\n").Replace("\\n", "\n");
                    if (string.IsNullOrWhiteSpace(danmakuItem.Text))
                    {
                        return null;
                    }

                    danmakuItem.StartX = string.IsNullOrWhiteSpace(valueArray[0]) ? 0f : float.Parse(valueArray[0], CultureInfo.InvariantCulture);
                    danmakuItem.StartY = string.IsNullOrWhiteSpace(valueArray[1]) ? 0f : float.Parse(valueArray[1], CultureInfo.InvariantCulture);
                    danmakuItem.EndX = danmakuItem.StartX;
                    danmakuItem.EndY = danmakuItem.StartY;

                    var opacitySplit = valueArray[2].Split('-');
                    danmakuItem.StartAlpha = ParseAlpha(opacitySplit[0]);
                    danmakuItem.EndAlpha = opacitySplit.Length > 1 ? ParseAlpha(opacitySplit[1]) : danmakuItem.StartAlpha;

                    danmakuItem.DurationMs = ParseDuration(valueArray[3], 1000);
                    if (danmakuItem.DurationMs == 0) return null;
                    danmakuItem.TranslationDurationMs = danmakuItem.DurationMs;
                    danmakuItem.TranslationDelayMs = 0;
                    danmakuItem.AlphaDurationMs = danmakuItem.DurationMs;
                    danmakuItem.AlphaDelayMs = 0;

                    if (valueArray.Length >= 7)
                    {
                        danmakuItem.RotateZ = string.IsNullOrWhiteSpace(valueArray[5]) ? 0f : float.Parse(valueArray[5], CultureInfo.InvariantCulture);
                        danmakuItem.RotateY = string.IsNullOrWhiteSpace(valueArray[6]) ? 0f : float.Parse(valueArray[6], CultureInfo.InvariantCulture);
                    }
                    else
                    {
                        danmakuItem.RotateZ = 0f;
                        danmakuItem.RotateY = 0f;
                    }

                    if (valueArray.Length >= 11)
                    {
                        danmakuItem.EndX = string.IsNullOrWhiteSpace(valueArray[7]) ? 0f : float.Parse(valueArray[7], CultureInfo.InvariantCulture);
                        danmakuItem.EndY = string.IsNullOrWhiteSpace(valueArray[8]) ? 0f : float.Parse(valueArray[8], CultureInfo.InvariantCulture);
                        if (!string.IsNullOrWhiteSpace(valueArray[9]))
                        {
                            danmakuItem.TranslationDurationMs = ParseDuration(valueArray[9]);
                        }

                        if (!string.IsNullOrWhiteSpace(valueArray[10]))
                        {
                            var translationDelayValue = valueArray[10];
                            danmakuItem.TranslationDelayMs = translationDelayValue == "０"
                                ? 0 : ParseDuration(translationDelayValue);
                        }
                    }

                    danmakuItem.HasOutline = valueArray.Length <= 11
                        || (valueArray[11] != "0" && !string.Equals(valueArray[11], "false", StringComparison.OrdinalIgnoreCase));
                    var font = valueArray.Length > 12 ? valueArray[12].Trim().Trim('"', '\'').Trim() : string.Empty;
                    danmakuItem.FontFamilyName = string.IsNullOrEmpty(font) || font == "null" ? "SimHei" : font;
                    danmakuItem.IsLinear = valueArray.Length <= 13 || valueArray[13].Trim() is "" or "0"
                        || string.Equals(valueArray[13].Trim(), "false", StringComparison.OrdinalIgnoreCase)
                        || valueArray[13].Trim() == "null";
                    if (valueArray.Length > 14)
                    {
                        if (valueArray[14].Length > MaxMotionPathLength) return null;
                        danmakuItem.MotionPath = ParseMotionPath(valueArray[14], out var exceedsPointLimit);
                        if (exceedsPointLimit) return null;
                    }
                    danmakuItem.KeepDefinedFontSize = true;
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Failed to parse advanced mode danmaku: {danmakuElem.Id} Exception: {ex.GetType().Name}");
                    return null;
                }
            }

            return danmakuItem;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Failed to parse danmaku: {danmakuElem.Id} Exception: {ex.Message}");
            return null;
        }
    }

    // Tokenize only the supported SVG polyline subset. Unknown commands or incomplete
    // coordinates discard the optional path, not the danmaku.
    [GeneratedRegex(@"\G[\s,]*(?:([MmLlHhVv])|([+-]?(?:\d+\.?\d*|\.\d+)(?:[eE][+-]?\d+)?))", RegexOptions.CultureInvariant)]
    private static partial Regex PathToken();

    private static IReadOnlyList<Vector2>? ParseMotionPath(string path, out bool exceedsPointLimit)
    {
        exceedsPointLimit = false;
        var points = new List<Vector2>();
        var current = Vector2.Zero;
        var command = '\0';
        float? x = null;
        var pos = 0;
        while (pos < path.Length)
        {
            var token = PathToken().Match(path, pos);
            if (!token.Success)
            {
                if (path.AsSpan(pos).Trim().IsEmpty) break;
                return null;
            }

            pos += token.Length;
            if (token.Groups[1].Success)
            {
                if (x.HasValue || (points.Count == 0 && token.ValueSpan[^1] is not ('M' or 'm'))
                    || (points.Count > 0 && token.ValueSpan[^1] is 'M' or 'm')) return null;
                command = token.ValueSpan[^1];
                // Every explicit command must be followed by at least one argument.
                if (!PathToken().Match(path, pos).Groups[2].Success) return null;
                continue;
            }

            if (command == '\0' || !float.TryParse(token.Groups[2].ValueSpan, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
                || !float.IsFinite(value)) return null;
            var relative = char.IsLower(command);
            switch (char.ToUpperInvariant(command))
            {
                case 'H':
                    current.X = relative ? current.X + value : value;
                    break;
                case 'V':
                    current.Y = relative ? current.Y + value : value;
                    break;
                default:
                    if (!x.HasValue)
                    {
                        x = value;
                        continue;
                    }
                    current = new Vector2(x.Value, value) + (relative ? current : Vector2.Zero);
                    x = null;
                    if (command is 'M' or 'm') command = relative ? 'l' : 'L';
                    break;
            }
            if (!float.IsFinite(current.X) || !float.IsFinite(current.Y)) return null;
            if (points.Count == MaxMotionPathPoints)
            {
                exceedsPointLimit = true;
                return null;
            }
            points.Add(current);
        }

        return !x.HasValue && points.Count > 1 ? points.AsReadOnly() : null;
    }

    private static byte ParseAlpha(string value)
        => (byte)(Math.Clamp(double.Parse(value, CultureInfo.InvariantCulture), 0, 1) * byte.MaxValue);

    private static ulong ParseDuration(string value, double multiplier = 1)
        => checked((ulong)Math.Max(double.Parse(value, CultureInfo.InvariantCulture) * multiplier, 0));

    private static Color ParseColor(uint colorValue)
    {
        colorValue = colorValue & 0xFFFFFF; // Ingore alpha
        var b = 0xFF & colorValue;
        var g = (0xFF00 & colorValue) >> 8;
        var r = (0xFF0000 & colorValue) >> 16;
        return Color.FromArgb(byte.MaxValue, (byte)r, (byte)g, (byte)b);
    }

    private static class BilibiliDanmakuSorter
    {
        public static void Sort(IList<DanmakuItem> list, CancellationToken cancellationToken)
            => Merge(list, 0, list.Count - 1, cancellationToken);

        private static void Merge(IList<DanmakuItem> list, int p, int r, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (p < r)
            {
                var mid = (p + r) / 2;
                Merge(list, p, mid, cancellationToken);
                Merge(list, mid + 1, r, cancellationToken);
                MergeArray(list, p, mid, r);
            }
        }

        private static void MergeArray(IList<DanmakuItem> list, int p, int mid, int r)
        {
            var tmp = new DanmakuItem[r - p + 1];
            int i = p, j = mid + 1;
            int m = mid, n = r;
            var k = 0;

            while (i <= m && j <= n)
            {
                if (list[i].StartMs < list[j].StartMs)
                {
                    tmp[k++] = list[i++];
                }
                else if (list[i].StartMs > list[j].StartMs)
                {
                    tmp[k++] = list[j++];
                }
                else if (list[i].Mode == DanmakuMode.Advanced)
                {
                    // Compare Id
                    if (Convert.ToUInt64(list[i].Id) <= Convert.ToUInt64(list[j].Id))
                    {
                        tmp[k++] = list[i++];
                    }
                    else
                    {
                        tmp[k++] = list[j++];
                    }
                }
                else
                {
                    tmp[k++] = list[i++];
                }
            }

            while (i <= m)
            {
                tmp[k++] = list[i++];
            }

            while (j <= n)
            {
                tmp[k++] = list[j++];
            }

            for (i = 0; i < r - p + 1; i++)
            {
                list[p + i] = tmp[i];
            }
        }
    }

    private sealed class DuplicatedDanmakuItem
    {
        public uint StartMs { get; set; }
        public uint Count { get; set; }
    }
}

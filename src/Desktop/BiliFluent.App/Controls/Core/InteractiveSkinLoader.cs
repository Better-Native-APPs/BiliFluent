// Copyright (c) BiliFluent. All rights reserved.

using Microsoft.UI.Xaml.Media.Imaging;
using System.Collections.Concurrent;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Imaging;

namespace BiliCopilot.UI.Controls.Core;

internal sealed record InteractiveSkinBitmaps(
    string SourceUrl,
    WriteableBitmap ChoiceButton,
    WriteableBitmap HudCard,
    WriteableBitmap HotspotDot);

/// <summary>
/// Downloads and slices Bilibili Stein 619x372 skin sprite sheets using <see cref="NativeCoverImageCache"/>.
/// Raw cropped BGRA8 pixel buffers are cached thread-safely across windows; <see cref="WriteableBitmap"/>
/// instances are materialized on the caller's UI thread. Any error degrades silently to null.
/// </summary>
internal static class InteractiveSkinLoader
{
    private const double ReferenceWidth = 619d;
    private const double ReferenceHeight = 372d;
    private const int MinValidWidth = 344;
    private const int MinValidHeight = 320;
    private const int MaxCachedSkins = 16;

    private static readonly ConcurrentDictionary<string, DecodedSkinSprites> DecodedCache = new(StringComparer.OrdinalIgnoreCase);

    internal static async Task<InteractiveSkinBitmaps?> LoadAsync(string? rawUrl, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(rawUrl)
            || !Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https"))
        {
            return null;
        }

        var key = uri.AbsoluteUri;
        try
        {
            // Keep the SynchronizationContext here so WriteableBitmap is always created on the caller's UI thread.
            var decoded = await GetDecodedAsync(uri, key, cancellationToken);
            if (decoded is null || cancellationToken.IsCancellationRequested) return null;

            return new InteractiveSkinBitmaps(
                key,
                CreateBitmap(decoded.ChoiceButton),
                CreateBitmap(decoded.HudCard),
                CreateBitmap(decoded.HotspotDot));
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static async Task<DecodedSkinSprites?> GetDecodedAsync(Uri uri, string key, CancellationToken cancellationToken)
    {
        if (DecodedCache.TryGetValue(key, out var cached)) return cached;

        var bytes = await NativeCoverImageCache.GetAsync(uri, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        var decoded = await DecodeAndSliceAsync(bytes, cancellationToken).ConfigureAwait(false);
        if (decoded is null) return null;

        if (DecodedCache.Count >= MaxCachedSkins) DecodedCache.Clear();
        DecodedCache[key] = decoded;
        return decoded;
    }

    private static async Task<DecodedSkinSprites?> DecodeAndSliceAsync(byte[] bytes, CancellationToken cancellationToken)
    {
        if (bytes.Length == 0) return null;
        using var memory = new MemoryStream(bytes, writable: false);
        using var randomAccess = memory.AsRandomAccessStream();
        var decoder = await BitmapDecoder.CreateAsync(randomAccess).AsTask(cancellationToken).ConfigureAwait(false);
        var width = (int)decoder.PixelWidth;
        var height = (int)decoder.PixelHeight;
        if (width < MinValidWidth || height < MinValidHeight) return null;

        var pixelData = await decoder.GetPixelDataAsync(
            BitmapPixelFormat.Bgra8,
            BitmapAlphaMode.Premultiplied,
            new BitmapTransform(),
            ExifOrientationMode.IgnoreExifOrientation,
            ColorManagementMode.DoNotColorManage).AsTask(cancellationToken).ConfigureAwait(false);
        var pixels = pixelData.DetachPixelData();
        if (pixels.Length < width * height * 4) return null;

        var scaleX = width / ReferenceWidth;
        var scaleY = height / ReferenceHeight;

        var choice = Crop(pixels, width, height, 0, 0, 619, 214, scaleX, scaleY);
        var hud = Crop(pixels, width, height, 0, 224, 240, 148, scaleX, scaleY);
        var dot = Crop(pixels, width, height, 248, 224, 96, 96, scaleX, scaleY);
        if (choice is null || hud is null || dot is null) return null;

        return new DecodedSkinSprites(choice, hud, dot);
    }

    private static CroppedSprite? Crop(
        byte[] source,
        int sourceWidth,
        int sourceHeight,
        int refX,
        int refY,
        int refW,
        int refH,
        double scaleX,
        double scaleY)
    {
        var x = Math.Clamp((int)Math.Round(refX * scaleX), 0, sourceWidth - 1);
        var y = Math.Clamp((int)Math.Round(refY * scaleY), 0, sourceHeight - 1);
        var w = Math.Min((int)Math.Round(refW * scaleX), sourceWidth - x);
        var h = Math.Min((int)Math.Round(refH * scaleY), sourceHeight - y);
        if (w <= 0 || h <= 0) return null;

        var target = new byte[w * h * 4];
        var sourceStride = sourceWidth * 4;
        var targetStride = w * 4;
        for (var row = 0; row < h; row++)
        {
            Buffer.BlockCopy(source, ((y + row) * sourceStride) + (x * 4), target, row * targetStride, targetStride);
        }

        return new CroppedSprite(w, h, target);
    }

    private static WriteableBitmap CreateBitmap(CroppedSprite sprite)
    {
        var bitmap = new WriteableBitmap(sprite.Width, sprite.Height);
        using var stream = bitmap.PixelBuffer.AsStream();
        stream.Write(sprite.Pixels, 0, sprite.Pixels.Length);
        bitmap.Invalidate();
        return bitmap;
    }

    private sealed record CroppedSprite(int Width, int Height, byte[] Pixels);

    private sealed record DecodedSkinSprites(
        CroppedSprite ChoiceButton,
        CroppedSprite HudCard,
        CroppedSprite HotspotDot);
}

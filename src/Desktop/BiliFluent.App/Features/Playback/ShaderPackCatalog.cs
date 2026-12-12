// Copyright (c) BiliFluent. All rights reserved.

using System.Collections.Immutable;

namespace BiliCopilot.UI.Features.Playback;

internal sealed record ShaderPackFile(string RelativePath, Uri PrimaryUrl, Uri FallbackUrl, long ByteSize, string Sha256);

internal sealed record ShaderPack(string Id, ImmutableArray<ShaderPackFile> Files)
{
    internal long ByteSize => Files.Sum(file => file.ByteSize);
}

internal static class ShaderPackCatalog
{
    internal const string Anime4K = "anime4k-full";
    internal const string ArtCNN = "artcnn";
    internal const string CuNNy = "cunny";
    internal const string Classic = "classic";

    internal static ImmutableArray<ShaderPack> Packs { get; } =
    [
        new(Anime4K,
        [
            Anime("glsl/Restore/Anime4K_Restore_CNN_S.glsl", 17136, "97c24dc370ab300c108bfaa09db7f175aeff343674842c299cf3940a3d330427"),
            Anime("glsl/Restore/Anime4K_Restore_CNN_Soft_M.glsl", 36016, "a78a2c76898e08e09e442a9628c64208c26e8e15789649b8755223f009794c02"),
            Anime("glsl/Restore/Anime4K_Restore_CNN_Soft_S.glsl", 17198, "9f6867f2ef42786729522d86fe24147cb4ea145418e3974df70496acf52dc392"),
            Anime("glsl/Restore/Anime4K_Restore_CNN_Soft_VL.glsl", 144204, "094334b0e20c1a201fe4941c7c68de72451e5aee9efb5524d7fb82b12dca64b9"),
            Anime("glsl/Restore/Anime4K_Restore_CNN_VL.glsl", 144075, "35036722733305cd4d4e57660b883bbe2569ba2914033c254327107d7b77e35e"),
            Anime("glsl/Upscale/Anime4K_Upscale_CNN_x2_VL.glsl", 146743, "5638fe31c37c151a3443fea3451a3ef91af073f4dbb9615f6c0d1e29db11493d"),
            Anime("glsl/Upscale%2BDenoise/Anime4K_Upscale_Denoise_CNN_x2_M.glsl", 37714, "8c72b042e2301fe66a45c3089720459148e2504cd72af16f9c0d5017ff14181e"),
            Anime("glsl/Upscale%2BDenoise/Anime4K_Upscale_Denoise_CNN_x2_VL.glsl", 146811, "359c48fe5a317fbc6b706ce368401eef496e84ed98abac7a43efebca2b65d79b"),
        ]),
        new(ArtCNN,
        [
            Art("ArtCNN_C4F16.glsl", 212905, "03d0b3d31cb82c898a94a46663021a3e8f02c5a21d69c5cfdf0208de4bfd453e"),
            Art("ArtCNN_C4F16_DN.glsl", 213279, "047f33cd43ca3751b00c7c81206e076ac921c1fbc06d49f23010a0b428271acf"),
            Art("ArtCNN_C4F16_DS.glsl", 213065, "57df650fddec3969e17799f5522c9b03dd2d33b1aeace237fef216bf3858125a"),
            Art("ArtCNN_C4F32.glsl", 761029, "f773bce6cf5fe7e5e5d599a695edd40df5cd7a20c3d08c4d164d07591d5bead3"),
            Art("ArtCNN_C4F32_DN.glsl", 763012, "6b51a6f7d75826c9492c3f78b5e60acffa24a71928e2d47c4a329423922a143c"),
            Art("ArtCNN_C4F32_DS.glsl", 761546, "a04c9cba6fbb8e6db9239d61848390208aedf8e348ef116e12174c803d22077e"),
        ]),
        new(CuNNy,
        [
            Funny("mpv/ds/CuNNy-4x12-DS.glsl", 90314, "eb8bac2b9229706cea27cd54d66c9f9f8d40fd37773a7fc9a4f27ee4f8faacff"),
            Funny("mpv/soft/CuNNy-4x12-SOFT.glsl", 89579, "d9ff715f59f0679cdf0d811dfb1f8481e296b7943a0d742eaf56fe7403b10f0f"),
            Funny("mpv/soft/CuNNy-fast-SOFT.glsl", 43450, "7f5077ebe18ac599f088e8d8c0401a195132bcc1b078c9f3bb2f1baf16a92c8c"),
            Funny("mpv/soft/CuNNy-veryfast-SOFT.glsl", 22674, "9c63e86ef43322c31b6def499e937d79edd0d8311fc318b76769d14235ccac63"),
        ]),
        new(Classic,
        [
            Prescaler("nnedi3-nns128-win8x4.hook", "nnedi3", 224861, "aecaf97f3546208beef703be6d659c78160bf88d02d55991548c3f236889f24e"),
            Prescaler("nnedi3-nns256-win8x4.hook", "nnedi3", 443579, "3e06e3bed88f3f2f6fd99135387a3c146365c841858c6416a6a0a90fa4f84326"),
            Prescaler("nnedi3-nns32-win8x4.hook", "nnedi3", 61001, "a0d5e3a82394715c3961598ea90f62518959ec3f836e7ba62558a3196ef1bb0b"),
            Prescaler("nnedi3-nns64-win8x4.hook", "nnedi3", 115541, "ad6b260942aef9489a389ae19ba8067930e8d26c63a82fb6e23901f570da9329"),
            Prescaler("gather/ravu-lite-ar-r3.hook", "Ravu", 127727, "59c7a71f24f1dc666f5a3865f180616fac564cc20f2223b0fb74db98bab0136d"),
            Prescaler("gather/ravu-lite-ar-r4.hook", "Ravu", 242021, "193fd848c68b2ff8dc41f5c6111e080a0b2b89414b8c77006f56a6d7ec981c4d"),
            Prescaler("gather/ravu-lite-r2.hook", "Ravu", 50109, "bb37fc46b755d8c77b8844c66203944fde19af779c615e2d56f2afe2bb6e1a0f"),
            Prescaler("gather/ravu-lite-r3.hook", "Ravu", 125321, "fc6b03f4e416e2a2e54f6198c66edece9c954130e9875e052415628df2945411"),
            Prescaler("gather/ravu-lite-r4.hook", "Ravu", 239609, "9b4a9885c765f1e9bfafa6a318e4a509048882630ac22ee4c3369390a9a54a95"),
        ]),
    ];

    internal static ShaderPack? Find(string packId) => Packs.FirstOrDefault(pack => pack.Id == packId);

    private static ShaderPackFile Anime(string path, long size, string sha)
        => Pin("bloc97/Anime4K", "v4.0.1", path, "Anime4K", size, sha);

    private static ShaderPackFile Art(string file, long size, string sha)
        => Pin("Artoriuz/ArtCNN", "v1.6.2", $"GLSL/{file}", "ArtCNN", size, sha);

    private static ShaderPackFile Funny(string path, long size, string sha)
        => Pin("funnyplanter/CuNNy", "906031bb00c15dd6a6bbbaa21c0eb0b724ca8437", path, "CuNNy", size, sha);

    private static ShaderPackFile Prescaler(string path, string folder, long size, string sha)
        => Pin("bjin/mpv-prescalers", "b3f0a59d68f33b7162051ea5970a5169558f0ea2", path, folder, size, sha);

    private static ShaderPackFile Pin(string repo, string reference, string path, string folder, long size, string sha)
        => new($"{folder}/{Path.GetFileName(path)}",
            new($"https://cdn.jsdelivr.net/gh/{repo}@{reference}/{path}"),
            new($"https://raw.githubusercontent.com/{repo}/{reference}/{path}"), size, sha);
}

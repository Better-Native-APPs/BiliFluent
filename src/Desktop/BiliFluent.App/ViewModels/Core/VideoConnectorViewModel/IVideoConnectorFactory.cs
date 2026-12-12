// Copyright (c) BiliFluent. All rights reserved.

using BiliCopilot.UI.Platform.Settings;
using BiliCopilot.UI.ViewModels.Components;
using BiliCopilot.UI.ViewModels.Items;
using Microsoft.Extensions.Logging;
using Richasy.BiliKernel.Bili.Authorization;
using Richasy.BiliKernel.Bili.Media;
using Richasy.BiliKernel.Bili.User;

namespace BiliCopilot.UI.ViewModels.Core;

/// <summary>Creates a video connector for an existing player.</summary>
public interface IVideoConnectorFactory
{
    VideoConnectorViewModel Create(PlayerViewModel parent);
}

internal sealed class VideoConnectorFactory(
    IPlayerService playerService,
    IRelationshipService relationshipService,
    IFavoriteService favoriteService,
    IViewLaterService viewLaterService,
    IBiliTokenResolver tokenResolver,
    AppViewModel app,
    NavigationViewModel navigation,
    PinnerViewModel pinner,
    ILogger<VideoConnectorViewModel> logger,
    ILogger<VideoItemViewModel> videoItemLogger,
    IAppSettingsService appSettings,
    Func<CommentMainViewModel> createComments) : IVideoConnectorFactory
{
    public VideoConnectorViewModel Create(PlayerViewModel parent)
        => new(parent, playerService, relationshipService, favoriteService, viewLaterService,
            tokenResolver, app, navigation, pinner, logger, videoItemLogger, appSettings, createComments);
}

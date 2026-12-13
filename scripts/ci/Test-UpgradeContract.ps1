$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$uiDir = 'src/Desktop/BiliFluent.App'
$exe = 'BiliCopilot.UI.exe'

function Read-ContractXml([string]$Path) {
    try {
        [xml](Get-Content -LiteralPath (Join-Path $root $Path) -Raw -Encoding UTF8)
    }
    catch {
        throw "${Path}: $($_.Exception.Message)"
    }
}

function Assert-Value([string]$Label, [string]$Actual, [string]$Expected) {
    if ($Actual -cne $Expected) {
        throw "${Label}: expected '$Expected', found '$Actual'."
    }
}

function Get-RequiredManifestNode([string]$XPath) {
    $nodes = $manifest.SelectNodes($XPath, $namespaces)
    if ($nodes.Count -ne 1) {
        throw "${manifestPath}: expected one '$XPath', found $($nodes.Count)."
    }

    $nodes[0]
}

$manifestPath = "$uiDir/Package.appxmanifest"
$manifest = Read-ContractXml $manifestPath
$namespaces = [System.Xml.XmlNamespaceManager]::new($manifest.NameTable)
$namespaces.AddNamespace('f', 'http://schemas.microsoft.com/appx/manifest/foundation/windows10')
$namespaces.AddNamespace('uap', 'http://schemas.microsoft.com/appx/manifest/uap/windows10')
$namespaces.AddNamespace('uap13', 'http://schemas.microsoft.com/appx/manifest/uap/windows10/13')
$namespaces.AddNamespace('desktop', 'http://schemas.microsoft.com/appx/manifest/desktop/windows10')
$namespaces.AddNamespace('com', 'http://schemas.microsoft.com/appx/manifest/com/windows10')

$identity = Get-RequiredManifestNode '/f:Package/f:Identity'
Assert-Value "$manifestPath Identity/@Name" ($identity.GetAttribute('Name')) 'BiliFluent'
Assert-Value "$manifestPath Identity/@Publisher" ($identity.GetAttribute('Publisher')) 'CN=BiliFluent'
$appXPath = '/f:Package/f:Applications/f:Application[@Id="App"]'
$app = Get-RequiredManifestNode $appXPath
Assert-Value "$manifestPath Application[@Id='App']/@Executable" ($app.GetAttribute('Executable')) '$targetnametoken$.exe'
$extensions = "$appXPath/f:Extensions"
$null = Get-RequiredManifestNode "$extensions/uap:Extension[@Category='windows.protocol']/uap:Protocol[@Name='bilibili']"

$toastClsid = '64DB9FDB-EF36-44D3-8DA6-04658D814915'
$toast = Get-RequiredManifestNode "$extensions/desktop:Extension[@Category='windows.toastNotificationActivation']/desktop:ToastNotificationActivation"
Assert-Value "$manifestPath ToastNotificationActivation/@ToastActivatorCLSID" ($toast.GetAttribute('ToastActivatorCLSID')) $toastClsid
$comXPath = "$extensions/com:Extension[@Category='windows.comServer']/com:ComServer/com:ExeServer"
$registrations = @{
    $toastClsid                            = '----AppNotificationActivated:'
    'C7A4D8B2-6F31-4E5A-9C12-8D4B7A2E91F0'   = '-RegisterForBGTaskServer'
}
foreach ($clsid in ($registrations.Keys | Sort-Object)) {
    $class = Get-RequiredManifestNode "$comXPath/com:Class[@Id='$clsid']"
    $server = $class.ParentNode
    Assert-Value "$manifestPath COM $clsid ExeServer/@Executable" ($server.GetAttribute('Executable')) $exe
    Assert-Value "$manifestPath COM $clsid ExeServer/@Arguments" ($server.GetAttribute('Arguments')) $registrations[$clsid]
}

$autoUpdate = Get-RequiredManifestNode '/f:Package/f:Properties/uap13:AutoUpdate/uap13:AppInstaller'
$installerFile = $autoUpdate.GetAttribute('File')
Assert-Value "$manifestPath AutoUpdate/AppInstaller/@File" $installerFile 'Update.appinstaller'
$installerPath = "$uiDir/$installerFile"
$installer = Read-ContractXml $installerPath
$installerNamespaces = [System.Xml.XmlNamespaceManager]::new($installer.NameTable)
$installerNamespaces.AddNamespace('ai', 'http://schemas.microsoft.com/appx/appinstaller/2021')
$uri = $installer.SelectSingleNode('/ai:AppInstaller/@Uri', $installerNamespaces)
if ($null -eq $uri) {
    throw "${installerPath}: missing AppInstaller/@Uri."
}
Assert-Value "$installerPath AppInstaller/@Uri" $uri.Value 'https://github.com/Better-Native-APPs/BiliFluent/releases/latest/download/Update.appinstaller'
$version = $identity.GetAttribute('Version')
$tag = if ([version]::Parse($version).Revision -gt 0) { "v$version-pre" } else { "v$version" }
$bundle = $installer.SelectNodes('/ai:AppInstaller/ai:MainBundle', $installerNamespaces)
if ($bundle.Count -ne 1 -or $null -ne $installer.SelectSingleNode('/ai:AppInstaller/ai:MainPackage', $installerNamespaces) -or
    $bundle[0].HasAttribute('ProcessorArchitecture')) { throw "${installerPath}: expected a single MainBundle without ProcessorArchitecture." }
Assert-Value "$installerPath AppInstaller/@Version" $installer.DocumentElement.GetAttribute('Version') $version
Assert-Value "$installerPath MainBundle/@Name" $bundle[0].GetAttribute('Name') 'BiliFluent'
Assert-Value "$installerPath MainBundle/@Publisher" $bundle[0].GetAttribute('Publisher') 'CN=BiliFluent'
Assert-Value "$installerPath MainBundle/@Version" $bundle[0].GetAttribute('Version') $version
Assert-Value "$installerPath MainBundle/@Uri" $bundle[0].GetAttribute('Uri') "https://github.com/Better-Native-APPs/BiliFluent/releases/download/$tag/BiliFluent_$version.msixbundle"

Import-Module (Join-Path $PSScriptRoot '../local-release/ReleaseMetadata.psm1') -Force
$expectedDeps = @((Get-ReleaseArtifactsTemplate $version).dependencies)
$depNodes = @($installer.SelectNodes('/ai:AppInstaller/ai:Dependencies/ai:Package', $installerNamespaces))
if ($depNodes.Count -ne $expectedDeps.Count) {
    throw "${installerPath}: expected $($expectedDeps.Count) Dependencies/Package entries, found $($depNodes.Count)."
}
foreach ($expectedDep in $expectedDeps) {
    $depFile = [IO.Path]::GetFileName([string]$expectedDep.relativePath)
    $matching = @($depNodes | Where-Object {
        $_.GetAttribute('Name') -ceq [string]$expectedDep.name -and
        $_.GetAttribute('ProcessorArchitecture') -ceq [string]$expectedDep.architecture
    })
    if ($matching.Count -ne 1) {
        throw "${installerPath}: missing unique dependency entry for $($expectedDep.name) ($($expectedDep.architecture))."
    }
    Assert-Value "$installerPath Dependency($($expectedDep.architecture))/@Publisher" $matching[0].GetAttribute('Publisher') ([string]$expectedDep.publisher)
    Assert-Value "$installerPath Dependency($($expectedDep.architecture))/@Version" $matching[0].GetAttribute('Version') ([string]$expectedDep.version)
    Assert-Value "$installerPath Dependency($($expectedDep.architecture))/@Uri" $matching[0].GetAttribute('Uri') "https://github.com/Better-Native-APPs/BiliFluent/releases/download/$tag/$depFile"
}
Write-Output 'PASS: MSIX identity, application, bilibili protocol, COM activators, and MainBundle AutoUpdate (+Dependencies)'

# Freeze names and evaluated values, including retired keys and gaps in the numbering.
$snapshot = @'
AppTheme=0
HideWhenCloseWindow=1
ShouldAskBeforeWindowClosed=2
ShouldSkipStartup=3
MainWindowPositionLeft=4
MainWindowPositionTop=5
IsMainWindowMaximized=6
MainWindowHeight=7
MainWindowWidth=8
PopularPageNavColumnWidth=9
IsPopularPageNavColumnManualHide=10
PopularPageLastSelectedSectionId=11
VideoPartitionPageNavColumnWidth=12
IsVideoPartitionPageNavColumnManualHide=13
VideoPartitionPageLastSelectedPartitionId=14
LastSelectedFeaturePage=15
AnimePageNavColumnWidth=16
IsAnimePageNavColumnManualHide=17
AnimePageLastSelectedSectionType=18
CinemaPageNavColumnWidth=19
IsCinemaPageNavColumnManualHide=20
CinemaPageLastSelectedSectionType=21
ArticlePartitionPageLastSelectedPartitionId=22
FollowsPageLastSelectedGroupId=23
LastSelectedFavoriteSection=24
LastSelectedMessageSection=25
PreferQuality=26
ManualVideoQuality=27
ShouldAutoPlay=28
LastSelectedLiveQuality=29
IsLiveAudioOnly=30
IsVideoPlayerPartsOnlyIndex=31
PlayerVolume=32
PlayerSpeed=33
IsPlayerSpeedEnhancement=34
SingleFastForwardAndRewindSpan=35
IsShowDanmaku=36
DanmakuOpacity=37
DanmakuArea=38
DanmakuFontSize=39
DanmakuSpeed=40
DanmakuFontFamily=41
IsDanmakuBold=42
DanmakuLocation=43
IsDanmakuStandardSize=44
DanmakuColor=45
AutoPlayNextRecommendVideo=46
AutoPlayNext=47
ShouldReportProgress=48
IsSubtitleEnabled=49
IsPgcPlayerPartsOnlyIndex=50
CopyAfterScreenshot=51
OpenAfterScreenshot=52
IsPlayerSpeedShare=53
AutoLoadHistory=54
IsNotificationEnabled=55
IsVideoMomentNotificationEnabled=56
PlayWithoutP2P=57
DefaultPlayerDisplayMode=58
PreferCodec=59
PreferDecode=60
PlayerType=61
GalleryWindowPositionLeft=62
GalleryWindowPositionTop=63
GalleryWindowWidth=64
GalleryWindowHeight=65
IsGalleryWindowMaximized=66
LastTenMomentIds=71
IsOpenGLSupport=75
PlayerWindowPositionLeft=76
PlayerWindowPositionTop=77
IsPlayerWindowMaximized=78
PlayerWindowHeight=79
PlayerWindowWidth=80
IsWebDavEnabled=81
SelectedWebDavConfigId=82
LastMomentSectionIsVideo=83
LastUserSpaceSectionIsVideo=84
ExternalPlayer=85
AppVersion=87
BewlyExtensionVersion=89
PlayNextWithoutTip=90
EndWithPlaylist=91
IsGpuChecked=92
IsTopNavBarShown=93
MTCBehavior=94
UseWebPlayerWhenLive=96
ShowSearchRecommend=97
ScrollAccelerate=98
DanmakuOutlineSize=99
IsRollingDanmakuEnabled=100
IsTopDanmakuEnabled=101
IsBottomDanmakuEnabled=102
IsChapterVisible=103
HideMainWindowOnPlay=104
UseIntegrationWhenSinglePlayWindow=105
PlayerPresenterMode=106
IsBottomProgressBarVisible=107
MpvLogLevel=108
AudioExclusiveEnabled=109
MaxVolume=110
HrSeek=111
MpvBuiltInProfile=112
CacheDir=113
CacheOnDisk=114
MaxCacheSeconds=115
MaxCacheSize=116
PreferAudioChannelLayout=117
CustomLibmpvPath=118
SubtitleFontSize=119
ScreenshotAction=120
CustomScreenshotFolderPath=121
SubtitleFontFamily=122
TempPlaybackRate=123
StepBackwardSecond=124
StepForwardSecond=125
IsDanmakuEnabled=126
UseExternalMpv=127
FirstOpenMpvEditor=128
DanmakuRenderer=129
D3D11AdapterName=130
VulkanDeviceName=131
MaxBackCacheSize=132
PlaybackExperience=135
ClassicPlayerBackend=136
ClassicPlayerDisplayMode=137
ClassicPlayerDecodePreference=138
ClassicExternalPlayerPath=139
ClassicUseWebPlayerWhenLive=140
DanmakuRendererMpvMigrated=141
DanmakuDefaultFontMigrated=142
IsCommandDanmakuEnabled=143
PlaybackStutterDiagnosticsEnabled=144
DisableMpvCurlForDiagnostics=145
UseDisplaySyncForDiagnostics=146
HomeRecommendationFeedSource=147
PerformanceSamplingEnabled=148
MpvBuiltInProfileAutoMigrated=149
AdaptiveDeviceCapMemory=150
RestoreInvalidFavoriteVideos=151
IsBackgroundNotificationEnabled=152
BackgroundNotificationIntervalMinutes=153
PauseBackgroundNotificationOnBatterySaver=154
AppLogLevel=155
IsErrorTelemetryEnabled=156
IsHighEnergyBarVisible=157
DanmakuFilterRules=158
PlaybackLoopMode=159
VideoCardDensity=160
'@
$baseline = [System.Collections.Generic.Dictionary[string, int]]::new([StringComparer]::Ordinal)
foreach ($row in ($snapshot -split '\r?\n')) {
    $name, $value = $row -split '=', 2
    $baseline.Add($name, [int]$value)
}
Assert-Value 'SettingNames snapshot count' $baseline.Count '149'

$settingsPath = 'src/Desktop/BiliFluent.App.Models/Constants/SettingNames.cs'
$source = Get-Content -LiteralPath (Join-Path $root $settingsPath) -Raw -Encoding UTF8
$source = $source -replace '(?s)/\*.*?\*/', '' -replace '(?m)//[^\r\n]*', ''
$enum = [regex]::Match($source, '\benum\s+SettingNames\s*(?::\s*int\s*)?\{(?<body>[^{}]*)\}')
if (-not $enum.Success) {
    throw "${settingsPath}: cannot parse the SettingNames enum."
}

# Accept the enum's declaration format; fail rather than skip unsupported member syntax.
$members = $enum.Groups['body'].Value -replace '(?m)^\s*\[[^\r\n]*\][ \t]*(?=\r?$)', ''
$actual = [System.Collections.Generic.Dictionary[string, int]]::new([StringComparer]::Ordinal)
$nextValue = 0
foreach ($part in ($members.Trim() -replace ',$', '' -split ',')) {
    $member = $part.Trim()
    if ($member -cnotmatch '^(?<name>[A-Za-z_][A-Za-z0-9_]*)(?:\s*=\s*(?<value>-?[0-9]+))?$') {
        throw "${settingsPath}: cannot parse SettingNames member '$member'."
    }
    $name = $Matches['name']
    if ($Matches.ContainsKey('value')) {
        $nextValue = [int]$Matches['value']
    }
    if ($actual.ContainsKey($name)) {
        throw "${settingsPath}: duplicate SettingNames member '$name'."
    }
    $actual.Add($name, $nextValue)
    $nextValue++
}
foreach ($name in ($baseline.Keys | Sort-Object)) {
    if (-not $actual.ContainsKey($name)) {
        throw "${settingsPath}: missing SettingNames.$name (expected $($baseline[$name]))."
    }
    Assert-Value "$settingsPath SettingNames.$name" $actual[$name] $baseline[$name]
}
foreach ($name in ($actual.Keys | Sort-Object)) {
    if (-not $baseline.ContainsKey($name) -and $actual[$name] -le 160) {
        throw "${settingsPath}: new SettingNames.$name must be greater than 160, found $($actual[$name])."
    }
}
Write-Output "PASS: $($baseline.Count) frozen SettingNames keys and values"

$projectPath = "$uiDir/BiliFluent.App.csproj"
$project = Read-ContractXml $projectPath
$assemblyNames = $project.SelectNodes('/Project//AssemblyName')
if ($assemblyNames.Count -ne 1) {
    throw "${projectPath}: expected one explicit AssemblyName, found $($assemblyNames.Count)."
}
foreach ($node in $assemblyNames) {
    Assert-Value "$projectPath AssemblyName" $node.InnerText.Trim() 'BiliCopilot.UI'
}
$outputTypes = $project.SelectNodes('/Project//OutputType')
if ($outputTypes.Count -eq 0) {
    throw "${projectPath}: missing executable OutputType."
}
foreach ($node in $outputTypes) {
    if ($node.InnerText.Trim() -notin @('WinExe', 'Exe')) {
        throw "${projectPath}: expected WinExe or Exe OutputType, found '$($node.InnerText)'."
    }
}
foreach ($node in $project.SelectNodes('/Project//UseAppHost')) {
    Assert-Value "$projectPath UseAppHost" $node.InnerText.Trim().ToLowerInvariant() 'true'
}
Write-Output "PASS: UI executable name is $exe"

foreach ($property in @('RootNamespace', 'StartupObject')) {
    $nodes = $project.SelectNodes("/Project/PropertyGroup/$property")
    if ($nodes.Count -ne 1) {
        throw "${projectPath}: expected one explicit $property, found $($nodes.Count)."
    }
    $expected = if ($property -eq 'RootNamespace') { 'BiliCopilot.UI' } else { 'BiliCopilot.UI.Program' }
    Assert-Value "$projectPath $property" $nodes[0].InnerText.Trim() $expected
}
foreach ($contract in @(
    @('src/Desktop/BiliFluent.App.Models/BiliFluent.App.Models.csproj', 'BiliCopilot.UI.Models'),
    @('src/Desktop/BiliFluent.ResourceGenerator/BiliFluent.ResourceGenerator.csproj', 'BiliCopilot.UI.ResourceGenerator')
)) {
    $contractPath, $contractName = $contract
    $contractProject = Read-ContractXml $contractPath
    foreach ($property in @('AssemblyName', 'RootNamespace')) {
        $nodes = $contractProject.SelectNodes("/Project/PropertyGroup/$property")
        if ($nodes.Count -ne 1) {
            throw "${contractPath}: expected one explicit $property, found $($nodes.Count)."
        }
        Assert-Value "$contractPath $property" $nodes[0].InnerText.Trim() $contractName
    }
}
Write-Output 'PASS: frozen Desktop assembly names, root namespaces, and UI startup object'

$relayPath = 'src/Libs/BiliFluent.Mpv.RelayCheck/BiliFluent.Mpv.RelayCheck.csproj'
$relay = Read-ContractXml $relayPath
$relayDir = Split-Path (Join-Path $root $relayPath) -Parent
$includes = $relay.SelectNodes('/Project//Compile[@Include]')
if ($includes.Count -eq 0) {
    throw "${relayPath}: no Compile Include links found."
}
$linkCount = 0
foreach ($node in $includes) {
    foreach ($include in ($node.GetAttribute('Include') -split ';')) {
        $include = $include.Trim()
        $relative = $include.Replace('\', [string][IO.Path]::DirectorySeparatorChar)
        if (-not $include -or -not (Test-Path -LiteralPath (Join-Path $relayDir $relative) -PathType Leaf)) {
            throw "${relayPath}: Compile Include '$include' does not resolve to an existing file."
        }
        $linkCount++
    }
}
Write-Output "PASS: $linkCount RelayCheck Compile Include links resolve"
exit 0

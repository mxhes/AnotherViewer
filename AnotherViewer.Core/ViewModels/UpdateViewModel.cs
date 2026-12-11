using System;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using AnotherViewer.Core.Updates;

namespace AnotherViewer.Core.ViewModels
{
    public enum UpdateState { Idle, Available, Downloading, Ready, Failed }

    /// <summary>
    /// The update banner's state: looks for a newer release, downloads it when asked (or in the background when
    /// "install automatically" is on) and hands it to the applier. Nothing here touches the UI thread or the file system.
    /// </summary>
    public sealed class UpdateViewModel : ObservableObject
    {
        public const string ReleasePageUrl = "https://github.com/mxhes/AnotherViewer/releases/latest";

        private readonly IUpdateSource _source;
        private readonly IUpdatePreparer _preparer;
        private readonly IUpdateApplier _applier;
        private readonly IShellActions _shell;
        private readonly SettingsManager _settings;
        private readonly AppVersion _current;
        private readonly ILogger? _logger;
        private CancellationTokenSource? _download;
        private string _staging = string.Empty;
        private bool _applied;
        private UpdateState _state = UpdateState.Idle;
        private UpdateInfo? _info;
        private double _progress;
        private string _statusMessage = string.Empty;
        private string? _refusedVersion;

        public UpdateViewModel(IUpdateSource source, IUpdatePreparer preparer, IUpdateApplier applier, IShellActions shell,
            SettingsManager settings, AppVersion current, ILogger? logger = null)
        {
            _source = source;
            _preparer = preparer;
            _applier = applier;
            _shell = shell;
            _settings = settings;
            _current = current;
            _logger = logger;
            UpdateNowCommand = new AsyncRelayCommand(UpdateNowAsync);
        }

        /// <summary>Raised when the update was handed over and the window has to close so the files can be swapped.</summary>
        public event Action? ShutdownRequested;

        public IAsyncRelayCommand UpdateNowCommand { get; }
        public UpdateState State { get => _state; private set { if (SetProperty(ref _state, value)) RaiseBanner(); } }
        public UpdateInfo? Info { get => _info; private set { if (SetProperty(ref _info, value)) RaiseBanner(); } }
        public double Progress { get => _progress; private set { if (SetProperty(ref _progress, value)) OnPropertyChanged(nameof(BannerText)); } }
        public string StatusMessage { get => _statusMessage; private set => SetProperty(ref _statusMessage, value); }
        public bool ShowBanner => _state != UpdateState.Idle && _info != null;

        public string BannerText
        {
            get
            {
                if (_info == null) return string.Empty;
                var v = _info.Version;
                return _state switch
                {
                    UpdateState.Available => _applier.CanApply ? $"Version {v} is available - Update now" : $"Version {v} is available - view release",
                    UpdateState.Downloading => $"Downloading version {v}... {(int)(_progress * 100)}%",
                    UpdateState.Ready => $"Version {v} is ready - it installs when you close the viewer",
                    UpdateState.Failed => $"Updating to version {v} failed - try again",
                    _ => string.Empty
                };
            }
        }

        private void RaiseBanner()
        {
            OnPropertyChanged(nameof(ShowBanner));
            OnPropertyChanged(nameof(BannerText));
        }

        /// <summary>Looks for a newer release. Background checks are silent and skipped when checking is turned off.</summary>
        public async Task CheckAsync(bool userInitiated)
        {
            if (!_settings.Current.CheckForUpdates && !userInitiated)
                return;
            if (_state is UpdateState.Downloading or UpdateState.Ready)
                return;

            UpdateInfo? info = null;
            try
            {
                info = await _source.CheckAsync(_current, CancellationToken.None);
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "Update check failed");
            }

            if (info == null)
            {
                _logger?.LogInformation("No newer version found (this is {Version})", _current);
                if (userInitiated)
                    StatusMessage = $"No newer version found. You have version {_current}.";
                return;
            }

            _logger?.LogInformation("Version {Version} is available", info.Version);
            StatusMessage = string.Empty;
            Info = info;
            State = UpdateState.Available;
            if (_settings.Current.AutoInstallUpdates && _applier.CanApply)
                await DownloadAsync(info);
        }

        private async Task DownloadAsync(UpdateInfo info)
        {
            if (_refusedVersion == info.Version.ToString())
            {
                // already refused for its signature in this run: do not download it again at every check
                StatusMessage = UpdateSignatureException.RefusalText;
                State = UpdateState.Failed;
                return;
            }
            if (_preparer.TryGetPrepared(info, out var prepared))
            {
                _staging = prepared;
                State = UpdateState.Ready;
                return;
            }

            _download = new CancellationTokenSource();
            Progress = 0;
            State = UpdateState.Downloading;
            try
            {
                _staging = await _preparer.PrepareAsync(info, new Progress<double>(p => Progress = p), _download.Token);
                State = UpdateState.Ready;
            }
            catch (OperationCanceledException)
            {
                State = UpdateState.Available;
            }
            catch (UpdateSignatureException ex)
            {
                _logger?.LogWarning("Version {Version} was refused: {Reason}", info.Version, ex.Message);
                _refusedVersion = info.Version.ToString();
                StatusMessage = ex.Message;
                State = UpdateState.Failed;
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "Downloading version {Version} failed", info.Version);
                StatusMessage = "Update download failed. It will be tried again at the next check.";
                State = UpdateState.Failed;
            }
            finally
            {
                _download?.Dispose();
                _download = null;
            }
        }

        private async Task UpdateNowAsync()
        {
            if (_info == null || _state == UpdateState.Downloading)
                return;
            if (!_applier.CanApply)
            {
                _shell.OpenUrl(ReleasePageUrl);
                return;
            }
            if (_state != UpdateState.Ready)
                await DownloadAsync(_info);
            if (_state != UpdateState.Ready)
                return;

            if (!TryApply(restart: true))
                return;
            ShutdownRequested?.Invoke();
        }

        /// <summary>Hands the staged release to the applier; a failure is shown and logged, never thrown, and can be retried.</summary>
        private bool TryApply(bool restart)
        {
            _applied = true;
            try
            {
                _applier.Apply(_staging, restart);
                return true;
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Could not start the update");
                _applied = false;
                StatusMessage = "Starting the update failed. It will be tried again.";
                State = UpdateState.Failed;
                return false;
            }
        }

        /// <summary>Call when the viewer is closing: cancels a running download, or installs a finished one (automatic mode only).</summary>
        public void OnViewerClosing()
        {
            if (_state == UpdateState.Downloading)
            {
                _download?.Cancel();
                return;
            }
            if (_state == UpdateState.Ready && !_applied && _settings.Current.AutoInstallUpdates && _applier.CanApply)
                TryApply(restart: false);
        }
    }
}

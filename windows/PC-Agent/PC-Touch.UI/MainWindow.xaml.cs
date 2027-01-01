using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using PCTouch.Auth;
using PCTouch.Core.Network;
using PCTouch.Core.Protocol;
using QRCoder;

namespace PCTouch.UI;

public partial class MainWindow : Window
{
    private readonly TrustStore _trustStore;
    private readonly PairingManager _pairing;
    private readonly SessionAuthenticator _auth;
    private readonly LanSignalingServer _server;
    private QrPairingPayload? _currentPayload;
    private string _currentBrowserUrl = "";

    public MainWindow()
    {
        InitializeComponent();
        _trustStore = new TrustStore();
        _pairing = new PairingManager(_trustStore);
        _auth = new SessionAuthenticator(_trustStore);
        _server = new LanSignalingServer(_trustStore, _pairing, _auth, ApprovePairingAsync);

        _server.Log += msg => Dispatcher.Invoke(() => LogText.Text = msg);
        _server.SessionAuthorized += _ => Dispatcher.Invoke(RefreshLists);
        _server.SessionEnded += (_, _) => Dispatcher.Invoke(RefreshLists);

        RemoteAccessCheck.IsChecked = _trustStore.RemoteAccessEnabled;
        Loaded += async (_, _) =>
        {
            await _server.StartAsync();
            StatusBadge.Text = $"LAN Ready · :{_server.Port}";
            var vdd = _server.VirtualDisplay.GetStatus();
            VddBadge.Text = vdd.DriverInstalled ? "Mode B: VDD Ready" : "Mode B: VDD Not Installed";
            GenerateQr();
            RefreshLists();
        };
        Closing += async (_, _) => await _server.DisposeAsync();
    }

    private Task<bool> ApprovePairingAsync(PendingPairing pending)
    {
        var tcs = new TaskCompletionSource<bool>();
        Dispatcher.Invoke(() =>
        {
            var res = MessageBox.Show(
                this,
                $"Device '{pending.DeviceName}' ({pending.Platform}) wants to pair.\n\nConfirm matching 6-digit code:\n\n    {pending.Sas}",
                "PC-Touch — Approve Pairing",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            RefreshLists();
            tcs.SetResult(res == MessageBoxResult.Yes);
        });
        return tcs.Task;
    }

    private void GenerateQr()
    {
        _currentPayload = _pairing.CreateQrSession(_server.GetLanWssUrls());
        var lanBase = _server.GetLanBrowserUrls().FirstOrDefault(u => !u.Contains("192.168.56."))
            ?? _server.GetLanBrowserUrls().FirstOrDefault()
            ?? $"https://127.0.0.1:{_server.Port}/";
        _currentBrowserUrl = $"{lanBase}#pair={Uri.EscapeDataString(_currentPayload.Token)}&pcId={Uri.EscapeDataString(_currentPayload.PcId)}";
        BrowserUrlText.Text = lanBase;
        PairingPinText.Text = $"PIN: {_pairing.ActivePin ?? "------"}";
        RenderActiveQr();
        QrExpiryText.Text = $"Single-use token · expires {DateTimeOffset.FromUnixTimeMilliseconds(_currentPayload.Exp).ToLocalTime():HH:mm:ss}";
    }

    private void RenderActiveQr()
    {
        if (_currentPayload is null) return;
        bool browserMode = BrowserQrRadio?.IsChecked == true;
        var qrText = browserMode ? _currentBrowserUrl : _pairing.SerializeQrPayload(_currentPayload);
        using var gen = new QRCodeGenerator();
        using var data = gen.CreateQrCode(qrText, QRCodeGenerator.ECCLevel.M);
        using var png = new PngByteQRCode(data);
        var bytes = png.GetGraphic(8);
        using var ms = new MemoryStream(bytes);
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.StreamSource = ms;
        bmp.EndInit();
        QrImage.Source = bmp;
    }

    private void QrMode_Changed(object sender, RoutedEventArgs e) => RenderActiveQr();

    private void CopyBrowserUrlBtn_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(_currentBrowserUrl))
        {
            Clipboard.SetText(_currentBrowserUrl);
            LogText.Text = "Copied Safari/Browser pairing link to clipboard.";
        }
    }

    private void RefreshLists()
    {
        ActiveSessionsList.Items.Clear();
        foreach (var s in _server.ActiveSessions)
        {
            ActiveSessionsList.Items.Add(new ListBoxItem { Content = $"{s.DeviceName} ({s.SessionId[..8]})", Tag = s.SessionId });
        }
        PairedDevicesList.Items.Clear();
        foreach (var d in _trustStore.GetPairedDevices())
        {
            var status = d.Revoked ? "REVOKED" : "Active";
            PairedDevicesList.Items.Add(new ListBoxItem { Content = $"{d.DeviceName} [{d.Platform}] — {status}", Tag = d.PairedDeviceId });
        }
    }

    private void RefreshQrBtn_Click(object sender, RoutedEventArgs e) => GenerateQr();

    private async void DisconnectBtn_Click(object sender, RoutedEventArgs e)
    {
        if (ActiveSessionsList.SelectedItem is ListBoxItem item && item.Tag is string sid)
        {
            await _server.TerminateSessionAsync(sid, "owner_terminated");
            RefreshLists();
        }
    }

    private async void RevokeBtn_Click(object sender, RoutedEventArgs e)
    {
        if (PairedDevicesList.SelectedItem is ListBoxItem item && item.Tag is string did)
        {
            await _server.RevokeDeviceAsync(did);
            LogText.Text = "Device revoked (use Unrevoke anytime to restore access).";
            RefreshLists();
        }
    }

    private void UnrevokeBtn_Click(object sender, RoutedEventArgs e)
    {
        if (PairedDevicesList.SelectedItem is ListBoxItem item && item.Tag is string did)
        {
            if (_trustStore.UnrevokeDevice(did))
            {
                LogText.Text = "Device restored — you can tap Connect on your phone again.";
            }
            RefreshLists();
        }
    }

    private async void RemoveBtn_Click(object sender, RoutedEventArgs e)
    {
        if (PairedDevicesList.SelectedItem is ListBoxItem item && item.Tag is string did)
        {
            await _server.RevokeDeviceAsync(did);
            _trustStore.RemoveDevice(did);
            LogText.Text = "Device removed from paired list.";
            RefreshLists();
        }
    }

    private void RemoteAccessCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_trustStore is null) return;
        _trustStore.RemoteAccessEnabled = RemoteAccessCheck.IsChecked == true;
        LogText.Text = _trustStore.RemoteAccessEnabled
            ? "Remote Access (Mode C) enabled — configure signaling server in Phase 5."
            : "Remote Access disabled (LAN Mode A only).";
    }

    private void StreamSetting_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_server is null || ResolutionCombo?.SelectedItem is not ComboBoxItem r || FpsCombo?.SelectedItem is not ComboBoxItem f) return;
        var parts = r.Content.ToString()!.Split('x');
        if (parts.Length == 2 && int.TryParse(parts[0], out var w) && int.TryParse(parts[1], out var h) && int.TryParse(f.Content.ToString(), out var fps))
        {
            _server.CurrentConfig = new StreamConfig(w, h, fps, _server.CurrentConfig.MaxBitrateKbps);
        }
    }
}

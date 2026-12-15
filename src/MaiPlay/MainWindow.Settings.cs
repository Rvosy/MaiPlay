using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using MaiPlay.Core;
using MaiPlay.Rendering;
using MaiPlay.Skins;

namespace MaiPlay;

public sealed partial class MainWindow
{
    private void Settings_Click(object? sender, RoutedEventArgs e)
    {
        Pause();
        RefreshDiagnostics();
        SettingsPanel.IsVisible = true;
        MainPage.IsEnabled = false;
        CloseSettingsButton.Focus();
    }

    private void CloseSettings_Click(object? sender, RoutedEventArgs e)
    {
        _sounds.StopPreview();
        SettingsPanel.IsVisible = false;
        MainPage.IsEnabled = true;
        SaveSettings();
        SettingsButton.Focus();
    }

    private void Sensors_Changed(object? sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _settings.ShowSensors = SensorToggle.IsChecked == true;
        Playfield.ShowSensors = _settings.ShowSensors;
        Playfield.InvalidateVisual();
        SaveSettings();
    }

    private void Celebration_Changed(object? sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _settings.CelebrateEnding = CelebrationToggle.IsChecked == true;
        SaveSettings();
        if (_generated?.Celebration == null || _session?.Mode != PlayMode.Algorithm) return;
        _session = CreateSession(_session.Chart);
        _session.Seek(Playfield.Time);
        UpdateFrame(Playfield.Time);
        RefreshDiagnostics();
    }

    private void HandDisplay_Changed(object? sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _settings.HighlightContacts = Playfield.HighlightContacts = ContactHighlightToggle.IsChecked == true;
        _settings.ShowHandMarkers = Playfield.ShowHandMarkers = HandMarkerToggle.IsChecked == true;
        _settings.ShowHandTrails = Playfield.ShowHandTrails = HandTrailToggle.IsChecked == true;
        Playfield.InvalidateVisual();
        SaveSettings();
    }

    private void Camera_Changed(object? sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        Playfield.Camera.Follow = (HeadFollow)FollowPicker.SelectedIndex;
        Playfield.Camera.Portrait = PortraitToggle.IsChecked == true;
        Playfield.Camera.InsetPortrait = InsetPortraitToggle.IsChecked == true;
        Playfield.Camera.HideCabinet = HideCabinetToggle.IsChecked == true;
        Playfield.InvalidateVisual();
        SaveSettings();
    }

    private void Shoulder_Click(object? sender, RoutedEventArgs e)
    {
        Playfield.Camera.Reset();
        Playfield.InvalidateVisual();
        SaveSettings();
    }

    private void Side_Click(object? sender, RoutedEventArgs e) => SetOrbit(-1.46f, .15f, 14, -.4f);
    private void Above_Click(object? sender, RoutedEventArgs e) => SetOrbit(-.18f, 1.24f, 16, -.4f);
    private void Wide_Click(object? sender, RoutedEventArgs e) => SetOrbit(-.65f, .19f, 33, -.8f);

    private void SetOrbit(float yaw, float pitch, float distance, float height)
    {
        Playfield.Camera.Reset(yaw, pitch, distance);
        Playfield.Camera.Y = height;
        Playfield.InvalidateVisual();
        SaveSettings();
    }

    private void Flat_Click(object? sender, RoutedEventArgs e) => SetView(ViewLayout.Flat);
    private void FirstPerson_Click(object? sender, RoutedEventArgs e) => SetView(ViewLayout.FirstPerson);
    private void ThirdPerson_Click(object? sender, RoutedEventArgs e) => SetView(ViewLayout.ThirdPerson);
    private void Dual_Click(object? sender, RoutedEventArgs e) => SetView(ViewLayout.Dual);

    private void SetView(ViewLayout layout)
    {
        if (_settings.Layout == layout) return;
        StopEnding();
        _settings.Layout = layout;
        RefreshView();
        SaveSettings();
    }

    private void RefreshView()
    {
        Playfield.Layout = _settings.Layout;
        SideTitle.IsVisible = _settings.Layout is ViewLayout.FirstPerson or ViewLayout.Dual;
        Grid.SetRow(SongMetadata, SideTitle.IsVisible ? 1 : 0);
        Grid.SetColumn(SongMetadata, SideTitle.IsVisible ? 0 : 1);
        FlatButton.Classes.Set("selected", _settings.Layout == ViewLayout.Flat);
        FirstPersonButton.Classes.Set("selected", _settings.Layout == ViewLayout.FirstPerson);
        ThirdPersonButton.Classes.Set("selected", _settings.Layout == ViewLayout.ThirdPerson);
        DualButton.Classes.Set("selected", _settings.Layout == ViewLayout.Dual);
        Playfield.InvalidateVisual();
    }

    private void PreviewSound_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (sender == PreviewButtonStrike) _sounds.PreviewButton();
            else _sounds.PreviewTap();
        }
        catch (Exception ex) { ShowError($"试听失败：{ex.Message}"); }
    }

    private void LoadDefaultAssets(List<string> warnings)
    {
        var path = AppSettings.DefaultSkinPath;
        var sfx = AppSettings.AssetDirectory("SFX");
        try
        {
            _skin = SkinLibrary.Load(path);
            Playfield.Skin = _skin;
            warnings.AddRange(_skin.Warnings);
        }
        catch (Exception e)
        {
            warnings.Add($"无法读取皮肤 {path}：{e.Message}");
        }
        try
        {
            var missing = _sounds.LoadDirectory(sfx);
            if (missing.Count > 0) warnings.Add($"缺失音效已静音：{string.Join("、", missing)}");
        }
        catch (Exception e)
        {
            warnings.Add($"无法读取音效：{e.Message}");
        }
        try { _sounds.LoadMistakeLaugh(LaughPath); }
        catch (Exception e) { warnings.Add($"无法读取失误笑声：{e.Message}"); }
        RefreshPreview();
    }

    private void RefreshPreview()
    {
        PreviewButtonStrike.IsEnabled = _sounds.Enabled && _sounds.ButtonVolume > 0;
        PreviewSoundButton.IsEnabled = _sounds.CanPreview && _sounds.Enabled && _sounds.Volume > 0;
    }

    private void Volume_Changed(object? sender, RangeBaseValueChangedEventArgs e) { if (_ready) ApplyVolumes(); }
    private void SoundEnabled_Changed(object? sender, RoutedEventArgs e) { if (_ready) ApplyVolumes(); }

    private void VisualOffset_Changed(object? sender, NumericUpDownValueChangedEventArgs e)
    {
        if (_ready) _settings.VisualOffsetMs = VisualOffsetInput.Value ?? 0;
    }

    private void Speed_Changed(object? sender, NumericUpDownValueChangedEventArgs e)
    {
        if (!_ready) return;
        ApplySpeeds();
        SaveSettings();
    }

    private void ApplySpeeds()
    {
        _settings.TapSpeed = (double)(TapSpeedInput.Value ?? 7.5m);
        _settings.TouchSpeed = (double)(TouchSpeedInput.Value ?? 7.5m);
        Playfield.TapSpeed = _settings.TapSpeed;
        Playfield.TouchSpeed = _settings.TouchSpeed;
        Playfield.InvalidateVisual();
    }

    private void ApplyVolumes()
    {
        _settings.MusicVolume = MusicSlider.Value / 100;
        _settings.ButtonVolume = ButtonSlider.Value / 100;
        _settings.SoundVolume = SoundSlider.Value / 100;
        _settings.SoundEnabled = SoundToggle.IsChecked == true;
        _audio.MusicVolume = (float)_settings.MusicVolume;
        _sounds.ButtonVolume = (float)_settings.ButtonVolume;
        _sounds.Volume = (float)_settings.SoundVolume;
        _sounds.Enabled = _settings.SoundEnabled;
        MusicLevel.Text = $"{MusicSlider.Value:0}%";
        ButtonLevel.Text = $"{ButtonSlider.Value:0}%";
        SoundLevel.Text = $"{SoundSlider.Value:0}%";
        RefreshPreview();
    }

    private void SaveSettings()
    {
        // 同时打开多个对照窗口时，预览参数不能覆盖日常配置。
        if (_preview) return;
        try { _settings.Save(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { ShowError($"设置无法保存：{e.Message}"); }
    }
}

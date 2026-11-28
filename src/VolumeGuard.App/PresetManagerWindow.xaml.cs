using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using VolumeGuard.Guard;

namespace VolumeGuard.App;

public partial class PresetManagerWindow : Window
{
    private readonly GuardSettings _settings;
    private readonly ObservableCollection<PresetEditItem> _items = new();
    private PresetEditItem? _current;
    private bool _loading = true;

    public PresetManagerWindow(GuardSettings settings)
    {
        _settings = settings;
        InitializeComponent();
        Reload(_settings.DefaultPresetId);
        _loading = false;
    }

    private void Reload(string? selectId)
    {
        _loading = true;
        _items.Clear();
        foreach (var p in _settings.Presets)
        {
            _items.Add(new PresetEditItem(p, p.Id == _settings.DefaultPresetId));
        }
        PresetList.ItemsSource = _items;
        var item = _items.FirstOrDefault(i => i.Model.Id == selectId) ?? _items.FirstOrDefault();
        PresetList.SelectedItem = item;
        _loading = false;
        LoadItem(item);
    }

    private void LoadItem(PresetEditItem? item)
    {
        _current = item;
        if (item == null) return;

        _loading = true;
        NameBox.Text = item.Model.Name;
        MinSlider.Value = item.Model.MinDb;
        MaxSlider.Value = item.Model.MaxDb;
        _loading = false;

        UpdateLabels();
        DefaultButton.IsEnabled = !item.IsDefault;
        DeleteButton.IsEnabled = _items.Count > 1;
        DefaultHint.Text = item.IsDefault
            ? "这是默认预设，新出现的应用和“跟随默认”的应用会使用它。"
            : $"默认预设是“{_settings.GetDefaultPreset().Name}”。";
    }

    private void PresetList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        if (PresetList.SelectedItem is PresetEditItem item)
            LoadItem(item);
    }

    private void NameBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading || _current == null) return;
        string name = NameBox.Text.Trim();
        if (name.Length == 0) return;
        if (name == _current.Model.Name) return;
        _current.Model.Name = name;
        _current.Refresh();
        _settings.Save();
    }

    private void NameBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_current != null && string.IsNullOrWhiteSpace(NameBox.Text))
            NameBox.Text = _current.Model.Name;
    }

    private void MinSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading || _current == null) return;
        var p = _current.Model;
        p.MinDb = Math.Round(e.NewValue * 2) / 2;
        if (p.MaxDb - p.MinDb < 2) p.MaxDb = p.MinDb + 2;
        ApplyRange();
    }

    private void MaxSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading || _current == null) return;
        var p = _current.Model;
        p.MaxDb = Math.Round(e.NewValue * 2) / 2;
        if (p.MaxDb - p.MinDb < 2) p.MinDb = p.MaxDb - 2;
        ApplyRange();
    }

    private void ApplyRange()
    {
        if (_current == null) return;
        var p = _current.Model;
        p.Normalize();

        _loading = true;
        MinSlider.Value = p.MinDb;
        MaxSlider.Value = p.MaxDb;
        _loading = false;

        UpdateLabels();
        _current.Refresh();
        _settings.Save();
    }

    private void UpdateLabels()
    {
        if (_current == null) return;
        MinValue.Text = $"{_current.Model.MinDb:F1} dB";
        MaxValue.Text = $"{_current.Model.MaxDb:F1} dB";
    }

    private void New_Click(object sender, RoutedEventArgs e)
    {
        var p = new RangePreset
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = UniqueName("新预设"),
            MinDb = _current?.Model.MinDb ?? -28,
            MaxDb = _current?.Model.MaxDb ?? -18,
        };
        _settings.Presets.Add(p);
        _settings.Save();
        Reload(p.Id);
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (_current == null || _items.Count <= 1) return;
        var p = _current.Model;
        if (MessageBox.Show(
                $"确定删除预设“{p.Name}”？\n使用它的应用会回到“跟随默认”。",
                "删除预设",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        _settings.RemovePreset(p);
        _settings.Save();
        Reload(_settings.DefaultPresetId);
    }

    private void SetDefault_Click(object sender, RoutedEventArgs e)
    {
        if (_current == null || _current.IsDefault) return;
        _settings.DefaultPresetId = _current.Model.Id;
        foreach (var item in _items)
            item.SetDefault(item.Model.Id == _settings.DefaultPresetId);
        _settings.Save();
        LoadItem(_current);
    }

    private void Done_Click(object sender, RoutedEventArgs e)
    {
        _settings.Normalize();
        _settings.Save();
        Close();
    }

    private string UniqueName(string baseName)
    {
        string name = baseName;
        int n = 2;
        while (_settings.Presets.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
            name = $"{baseName} {n++}";
        return name;
    }

    protected override void OnClosed(EventArgs e)
    {
        _settings.Normalize();
        _settings.Save();
        base.OnClosed(e);
    }
}

public sealed class PresetEditItem : INotifyPropertyChanged
{
    public PresetEditItem(RangePreset model, bool isDefault)
    {
        Model = model;
        IsDefault = isDefault;
    }

    public RangePreset Model { get; }
    public string Name => Model.Name;
    public string RangeText => $"{Model.MinDb:F0} … {Model.MaxDb:F0} dB";
    public string DefaultMark => IsDefault ? "默认" : "";
    public Visibility DefaultVisibility => IsDefault ? Visibility.Visible : Visibility.Collapsed;
    public bool IsDefault { get; private set; }

    public void Refresh()
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(RangeText));
    }

    public void SetDefault(bool value)
    {
        if (IsDefault == value) return;
        IsDefault = value;
        OnPropertyChanged(nameof(IsDefault));
        OnPropertyChanged(nameof(DefaultMark));
        OnPropertyChanged(nameof(DefaultVisibility));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged(string name) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

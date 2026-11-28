using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace VolumeGuard.Guard;

/// <summary>一个可命名的目标响度区间预设。</summary>
public sealed class RangePreset : INotifyPropertyChanged
{
    private string _name = "新预设";
    private double _minDb = -28;
    private double _maxDb = -18;

    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Name
    {
        get => _name;
        set => Set(ref _name, value);
    }

    /// <summary>目标区间下限（dBFS）。</summary>
    public double MinDb
    {
        get => _minDb;
        set => Set(ref _minDb, value);
    }

    /// <summary>目标区间上限（dBFS）。</summary>
    public double MaxDb
    {
        get => _maxDb;
        set => Set(ref _maxDb, value);
    }

    public RangePreset Clone() => new()
    {
        Id = Id,
        Name = Name,
        MinDb = MinDb,
        MaxDb = MaxDb,
    };

    public void Normalize()
    {
        MinDb = Math.Clamp(MinDb, -60, -5);
        MaxDb = Math.Clamp(MaxDb, -58, -3);
        if (MaxDb - MinDb < 2) MaxDb = MinDb + 2;
        if (MaxDb > -3)
        {
            MaxDb = -3;
            MinDb = Math.Min(MinDb, -5);
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}

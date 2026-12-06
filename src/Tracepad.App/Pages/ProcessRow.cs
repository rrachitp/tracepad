using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using Tracepad.Core;
using Tracepad.Core.Model;
using Tracepad.Theme.Mcu;

namespace Tracepad.App.Pages;

public sealed class ProcessRow : ObservableObject
{
    private string _name = "";
    private string _cpuText = "";
    private string _memoryText = "";
    private string _diskText = "";
    private string _gpuText = "";
    private string _networkText = "";
    private string _threadsText = "";
    private string _countText = "";
    private double _indent;
    private double _heat;
    private bool _hasChildren;
    private bool _expanded;
    private bool _showCount;
    private IBrush? _avatarBackground;
    private IBrush? _avatarForeground;

    public ProcessRow(ProcessKey key) => Key = key;

    public ProcessKey Key { get; }

    public ProcessStats? Stats { get; private set; }

    public double SortCpu { get; private set; }

    public long SortMemory { get; private set; }

    public string Name { get => _name; private set => SetProperty(ref _name, value); }

    public string Initial => string.IsNullOrEmpty(Name) ? "?" : Name[..1].ToUpperInvariant();

    public string PidText => Key.Pid.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public string CpuText { get => _cpuText; private set => SetProperty(ref _cpuText, value); }

    public string MemoryText { get => _memoryText; private set => SetProperty(ref _memoryText, value); }

    public string GpuText { get => _gpuText; private set => SetProperty(ref _gpuText, value); }

    public string DiskText { get => _diskText; private set => SetProperty(ref _diskText, value); }

    public string NetworkText { get => _networkText; private set => SetProperty(ref _networkText, value); }

    public string ThreadsText { get => _threadsText; private set => SetProperty(ref _threadsText, value); }

    public string CountText { get => _countText; private set => SetProperty(ref _countText, value); }

    public bool ShowCount { get => _showCount; private set => SetProperty(ref _showCount, value); }

    public double Indent { get => _indent; private set => SetProperty(ref _indent, value); }

    public double Heat { get => _heat; private set => SetProperty(ref _heat, value); }

    public bool HasChildren { get => _hasChildren; private set => SetProperty(ref _hasChildren, value); }

    public bool Expanded { get => _expanded; private set => SetProperty(ref _expanded, value); }

    public IBrush? AvatarBackground { get => _avatarBackground; private set => SetProperty(ref _avatarBackground, value); }

    public IBrush? AvatarForeground { get => _avatarForeground; private set => SetProperty(ref _avatarForeground, value); }

    public void Update(ProcessStats stats, int depth, bool hasChildren, bool expanded, double cpu, long memory, int descendants, bool hasNetwork, bool hasGpu = false)
    {
        var nameChanged = Name != stats.Name;
        Stats = stats;
        Name = stats.Name;
        SortCpu = cpu;
        SortMemory = memory;
        CpuText = Format.Percent(cpu);
        MemoryText = Format.Bytes(memory);
        GpuText = hasGpu && stats.GpuPercent is { } g ? Format.Percent(g) : "–";
        DiskText = stats.DiskPerSec is { } d ? (d < 1 ? "0 B/s" : Format.Rate(d)) : "–";
        NetworkText = hasNetwork && stats.NetPerSec is { } n ? (n < 1 ? "0 B/s" : Format.Rate(n)) : "–";
        ThreadsText = stats.Threads.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Indent = depth * 18;
        HasChildren = hasChildren;
        Expanded = expanded;
        ShowCount = hasChildren && !expanded;
        CountText = descendants > 0 ? $"+{descendants}" : "";
        Heat = Math.Clamp(cpu / 60.0, 0, 1) * 0.32;
        if (nameChanged || AvatarBackground is null)
        {
            OnPropertyChanged(nameof(Initial));
        }
    }

    public void RefreshAvatar(bool dark)
    {
        var hue = 0.0;
        foreach (var ch in Name.ToUpperInvariant())
        {
            hue = (hue * 31 + ch) % 360;
        }

        AvatarBackground = new SolidColorBrush(Color.FromUInt32(Hct.From(hue, 36, dark ? 30 : 88).ToInt()));
        AvatarForeground = new SolidColorBrush(Color.FromUInt32(Hct.From(hue, 36, dark ? 90 : 20).ToInt()));
    }
}

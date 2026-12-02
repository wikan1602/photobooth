using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace PhotoBooth.App.ViewModels;

/// <summary>One photo position in the session: empty until captured, retakeable during review.</summary>
public sealed partial class ShotSlotViewModel : ObservableObject
{
    private readonly Func<int, Task> _retake;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasImage))]
    private BitmapSource? _image;

    public ShotSlotViewModel(int index, Func<int, Task> retake)
    {
        Index = index;
        _retake = retake;
    }

    public int Index { get; }

    public string Label => $"Photo {Index + 1}";

    public bool HasImage => Image is not null;

    [RelayCommand]
    private Task RetakeAsync() => _retake(Index);
}

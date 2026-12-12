using System.ComponentModel;
using BorisPeople.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI;

namespace BorisPeople;

/// <summary>
/// Round avatar: coloured initials, replaced by the profile photo once one is loaded.
/// The colour pair is picked from the user's ID so a person keeps the same colour everywhere.
/// </summary>
public sealed class Avatar : Grid
{
    // Background / foreground pairs from the redesign.
    private static readonly (Color Back, Color Fore)[] Palette =
    [
        (Color.FromArgb(255, 0xDC, 0xE9, 0xF7), Color.FromArgb(255, 0x0F, 0x54, 0x8C)),
        (Color.FromArgb(255, 0xE8, 0xE1, 0xF5), Color.FromArgb(255, 0x5C, 0x2E, 0x91)),
        (Color.FromArgb(255, 0xDF, 0xF0, 0xE3), Color.FromArgb(255, 0x0B, 0x5A, 0x2A)),
        (Color.FromArgb(255, 0xF7, 0xE6, 0xD7), Color.FromArgb(255, 0x8A, 0x3B, 0x00)),
        (Color.FromArgb(255, 0xF1, 0xDC, 0xE2), Color.FromArgb(255, 0x8B, 0x1E, 0x3F)),
        (Color.FromArgb(255, 0xDD, 0xEE, 0xF0), Color.FromArgb(255, 0x00, 0x55, 0x5E))
    ];

    private readonly Ellipse _circle = new();
    private readonly TextBlock _initials = new()
    {
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        FontWeight = Microsoft.UI.Text.FontWeights.SemiBold
    };
    private readonly Ellipse _photo = new() { Visibility = Visibility.Collapsed };
    private readonly ImageBrush _photoBrush = new() { Stretch = Stretch.UniformToFill };
    private DirectoryUser? _subscribed;

    public static readonly DependencyProperty UserProperty = DependencyProperty.Register(
        nameof(User), typeof(DirectoryUser), typeof(Avatar), new PropertyMetadata(null, (d, _) => ((Avatar)d).Refresh()));

    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(
        nameof(Size), typeof(double), typeof(Avatar), new PropertyMetadata(36d, (d, _) => ((Avatar)d).Refresh()));

    public DirectoryUser? User
    {
        get => (DirectoryUser?)GetValue(UserProperty);
        set => SetValue(UserProperty, value);
    }

    public double Size
    {
        get => (double)GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }

    public Avatar()
    {
        _photo.Fill = _photoBrush;
        Children.Add(_circle);
        Children.Add(_initials);
        Children.Add(_photo);
        VerticalAlignment = VerticalAlignment.Center;
        Unloaded += (_, _) => Subscribe(null);
        Loaded += (_, _) => Subscribe(User);
        Refresh();
    }

    private void Refresh()
    {
        Width = Height = Size;
        _initials.FontSize = Math.Round(Size * 0.36);
        Subscribe(User);

        var user = User;
        var (back, fore) = Palette[user is null ? 0 : (int)((uint)StableHash(user.Id) % Palette.Length)];
        _circle.Fill = new SolidColorBrush(back);
        _initials.Foreground = new SolidColorBrush(fore);
        _initials.Text = user?.Initials ?? string.Empty;
        UpdatePhoto();
    }

    private void UpdatePhoto()
    {
        var photo = User?.Photo;
        _photoBrush.ImageSource = photo;
        _photo.Visibility = photo is null ? Visibility.Collapsed : Visibility.Visible;
    }

    // The same user object is shown in several places, so follow its Photo as it loads.
    private void Subscribe(DirectoryUser? user)
    {
        if (ReferenceEquals(_subscribed, user))
        {
            return;
        }

        if (_subscribed is not null)
        {
            _subscribed.PropertyChanged -= User_PropertyChanged;
        }

        _subscribed = user;
        if (user is not null)
        {
            user.PropertyChanged += User_PropertyChanged;
        }
    }

    private void User_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DirectoryUser.Photo))
        {
            UpdatePhoto();
        }
    }

    // string.GetHashCode is randomised per process; this keeps colours the same between launches.
    private static int StableHash(string value)
    {
        unchecked
        {
            var hash = 23;
            foreach (var c in value)
            {
                hash = hash * 31 + c;
            }
            return hash;
        }
    }
}

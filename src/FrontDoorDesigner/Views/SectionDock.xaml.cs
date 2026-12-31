using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FrontDoorDesigner.Infrastructure;
using FrontDoorDesigner.Localization;
using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Views;

/// <summary>Нижний ряд значков главного экрана.</summary>
public partial class SectionDock : UserControl
{
    public sealed class Item : ObservableObject
    {
        private readonly HomeSectionInfo _info;
        private bool _selected, _lit;

        internal Item(HomeSectionInfo info, Geometry? data, Geometry? details) => (_info, Data, Details) = (info, data, details);

        public HomeSection Section => _info.Section;
        public Geometry? Data { get; }
        public Geometry? Details { get; }
        public bool IsEnabled => _info.Enabled;
        public string Title => Strings.Instance[_info.TextKey];
        public string? Hint => _info.Enabled ? null : Strings.Instance["section.later"];
        public bool IsSelected { get => _selected; set => Set(ref _selected, value); }
        /// <summary>Мышь на подписи этого раздела у двери.</summary>
        public bool IsLit { get => _lit; set => Set(ref _lit, value); }
        internal void Reread() => OnPropertyChanged(string.Empty);
    }

    private readonly Item[] _items;

    public event Action<HomeSection>? Picked;
    public event Action<HomeSection?>? Pointed;

    public SectionDock()
    {
        InitializeComponent();
        _items = HomeSectionInfo.All.Select(i => new Item(i, TryFindResource(i.IconKey) as Geometry, TryFindResource(i.DetailsKey) as Geometry)).ToArray();
        Items.ItemsSource = _items;
        Strings.Instance.PropertyChanged += (_, _) => { foreach (var item in _items) item.Reread(); };
    }

    public void Select(HomeSection section)
    {
        foreach (var item in _items) (item.IsSelected, item.IsLit) = (item.Section == section, false);
    }

    public void Light(HomeSection? section)
    {
        foreach (var item in _items) item.IsLit = item.Section == section;
    }

    private static HomeSection Of(object sender) => ((Item)((FrameworkElement)sender).DataContext).Section;

    private void OnClick(object sender, RoutedEventArgs e) => Picked?.Invoke(Of(sender));
    private void OnEnter(object sender, MouseEventArgs e) => Pointed?.Invoke(Of(sender));
    private void OnLeave(object sender, MouseEventArgs e) => Pointed?.Invoke(null);
}

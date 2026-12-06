using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Input;
using System.IO;
using ClipForge.Editor;

namespace ClipForge;

public sealed partial class AudioStudioView
{
    private List<ClipEntry> _allClips = [];
    private readonly TextBox _searchClips = new();
    private Grid? _workspaceTop, _studioRoot;
    private Border? _libraryPane;
    private GridSplitter? _libraryDivider, _timelineDivider;
    private FrameworkElement? _timelinePane;
    private Button? _openMontage, _backLibrary, _toggleMixer;
    private TextBlock? _workspaceHeading, _previewBadge;
    private bool _montageMode;
    private double _libraryWidth=340;
    internal event Action? OpenMontageRequested, OpenLibraryRequested;
    private Border? _mixerPane;
    private GridSplitter? _mixerDivider;
    private ColumnDefinition? _mixerColumn,_mixerDividerColumn;
    private double _mixerWidth=246;
    private bool _mixerVisible=true;
    private static Brush StudioBg=>ColorBrush("#14151D");
    private static Brush StudioPanel=>ColorBrush("#191B24");
    private static Brush StudioLine=>ColorBrush("#2B2D39");

    private Border StudioCard(UIElement child)=>new()
    {
        Background=StudioBg,BorderBrush=StudioLine,BorderThickness=new Thickness(1),
        CornerRadius=new CornerRadius(10),ClipToBounds=true,Child=child
    };
    private static void Put(Grid parent,UIElement child,int row,int column=0)
    {Grid.SetRow(child,row);Grid.SetColumn(child,column);parent.Children.Add(child);}
    private static TextBlock SmallLabel(string text,double size=11)=>new()
    {Text=text,FontSize=size,Foreground=ColorBrush("#9699AD"),VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
    private Button Compact(string text,string tooltip,RoutedEventHandler handler,bool primary=false)
    {
        var b=MakeButton(text,handler);b.Background=primary?_purple:ColorBrush("#252733");
        b.Padding=new Thickness(10,4,10,4);b.Margin=new Thickness(0,0,5,0);
        b.MinHeight=30;b.FontSize=12;b.ToolTip=tooltip;
        System.Windows.Automation.AutomationProperties.SetName(b,tooltip);
        return b;
    }
    private void IconButton(Button button,string glyph,string label)
    {
        button.Content=new TextBlock{Text=glyph,FontFamily=new FontFamily("Segoe MDL2 Assets"),FontSize=14};
        button.ToolTip=label;button.Padding=new Thickness(8,3,8,3);button.MinHeight=30;button.Width=34;
        button.Margin=new Thickness(0,0,5,0);button.Background=ColorBrush("#252733");
        System.Windows.Automation.AutomationProperties.SetName(button,label);
    }
    private Button Glyph(string glyph,string label,RoutedEventHandler handler)
    {var b=Compact("",label,handler);IconButton(b,glyph,label);return b;}
    private static GridSplitter Divider(bool horizontal)=>new()
    {
        Width=horizontal?double.NaN:9,Height=horizontal?9:double.NaN,
        HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Stretch,
        ResizeDirection=horizontal?GridResizeDirection.Rows:GridResizeDirection.Columns,
        ResizeBehavior=GridResizeBehavior.PreviousAndNext,
        Background=ColorBrush("#22242E"),ShowsPreview=true,
        Cursor=horizontal?Cursors.SizeNS:Cursors.SizeWE
    };
    private List<ClipEntry> FilterClips(IEnumerable<ClipEntry> entries)
    {
        string filter=_searchClips.Text.Trim();
        return entries.Where(e=>filter.Length==0||e.DisplayName.Contains(filter,StringComparison.OrdinalIgnoreCase)||
            e.Detail.Contains(filter,StringComparison.OrdinalIgnoreCase)||e.Kind.Contains(filter,StringComparison.OrdinalIgnoreCase)).ToList();
    }

    private void BuildInterface()
    {
        Background=ColorBrush("#11121A");
        var root=new Grid { VerticalAlignment=VerticalAlignment.Stretch, HorizontalAlignment=HorizontalAlignment.Stretch };
        _studioRoot=root;
        root.RowDefinitions.Add(new(){Height=GridLength.Auto});
        root.RowDefinitions.Add(new(){Height=new GridLength(1.25,GridUnitType.Star),MinHeight=150});
        root.RowDefinitions.Add(new(){Height=new GridLength(9)});
        root.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star),MinHeight=190});
        root.RowDefinitions.Add(new(){Height=GridLength.Auto});

        // Export and mixer controls are always reachable, even when the mixer is hidden.
        var actions=new DockPanel{LastChildFill=true,Margin=new Thickness(0,0,0,10)};
        var right=new StackPanel{Orientation=Orientation.Horizontal};
        _backLibrary=Compact("Bibliothèque","Revenir aux clips",(_,_)=>OpenLibraryRequested?.Invoke());
        _openMontage=Compact("Monter ce clip","Ouvrir le clip sélectionné dans Montage",(_,_)=>OpenMontageRequested?.Invoke(),true);
        _toggleMixer=Compact("Mixeur","Afficher ou masquer le mixeur",(_,_)=>ToggleMixer());
        right.Children.Add(_backLibrary);
        right.Children.Add(_openMontage);
        right.Children.Add(_toggleMixer);
        _exportButton=Compact("Exporter MP4","Exporter le montage",async(_,_)=>{
            if(_exporting||_loading||!_ready||_closed)return;
            _exportTask=ExportMontageAsync();await _exportTask;
        },true);
        right.Children.Add(_exportButton);
        right.Children.Add(CreateCancelButton());
        DockPanel.SetDock(right,Dock.Right);actions.Children.Add(right);
        _workspaceHeading=SmallLabel("MES MOMENTS  /  BIBLIOTHÈQUE",11);
        actions.Children.Add(_workspaceHeading);Put(root,actions,0);

        var top=new Grid();
        _workspaceTop=top;
        top.ColumnDefinitions.Add(new(){Width=new GridLength(216),MinWidth=160,MaxWidth=340});
        top.ColumnDefinitions.Add(new(){Width=new GridLength(9)});
        top.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star),MinWidth=280});
        _mixerDividerColumn=new(){Width=new GridLength(9)};
        _mixerColumn=new(){Width=new GridLength(_mixerWidth),MinWidth=205,MaxWidth=380};
        top.ColumnDefinitions.Add(_mixerDividerColumn);top.ColumnDefinitions.Add(_mixerColumn);

        var libraryPanel=new DockPanel();
        var libraryHeader=new StackPanel{Margin=new Thickness(10,9,10,7)};
        var libraryTitle=new DockPanel();
        var refresh=Glyph("\uE72C","Actualiser les clips",(_,_)=>RefreshLibrary());
        refresh.Margin=new Thickness(0);DockPanel.SetDock(refresh,Dock.Right);libraryTitle.Children.Add(refresh);
        var titleLine=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        titleLine.Children.Add(new TextBlock{Text="Mes clips",FontSize=14,FontWeight=FontWeights.SemiBold});
        _libraryCount.FontSize=10;_libraryCount.Foreground=_muted;_libraryCount.Margin=new Thickness(6,0,0,0);
        titleLine.Children.Add(_libraryCount);libraryTitle.Children.Add(titleLine);libraryHeader.Children.Add(libraryTitle);
        _searchClips.Background=ColorBrush("#101119");_searchClips.Foreground=Brushes.White;
        _searchClips.BorderBrush=StudioLine;_searchClips.Padding=new Thickness(7,5,7,5);_searchClips.Margin=new Thickness(0,7,0,0);
        _searchClips.ToolTip="Rechercher un clip par nom, date ou type";
        System.Windows.Automation.AutomationProperties.SetName(_searchClips,"Rechercher un clip");
        var searchGrid=new Grid();
        var placeholder=SmallLabel("Rechercher un clip",11);placeholder.IsHitTestVisible=false;placeholder.Margin=new Thickness(9,8,3,0);
        searchGrid.Children.Add(_searchClips);searchGrid.Children.Add(placeholder);libraryHeader.Children.Add(searchGrid);
        _searchClips.TextChanged+=(_,_)=>{
            placeholder.Visibility=_searchClips.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
            _refreshingLibrary=true;
            try{var items=FilterClips(_allClips);_library.ItemsSource=items;_libraryCount.Text=items.Count.ToString();_library.SelectedItem=items.FirstOrDefault(e=>e.FilePath==_clipPath);}
            finally{_refreshingLibrary=false;}
        };
        DockPanel.SetDock(libraryHeader,Dock.Top);libraryPanel.Children.Add(libraryHeader);
        _library.Background=StudioBg;_library.Foreground=Brushes.White;_library.BorderThickness=new Thickness(0);_library.Margin=new Thickness(4,0,4,4);
        var factory=new FrameworkElementFactory(typeof(ClipTile));
        factory.SetBinding(ClipTile.FileProperty,new Binding("FilePath"));
        factory.SetBinding(ClipTile.TitleProperty,new Binding("DisplayName"));
        factory.SetBinding(ClipTile.DetailProperty,new Binding("Detail"));
        _library.ItemTemplate=new DataTemplate{VisualTree=factory};
        _library.SelectionChanged+=async(_,_)=>{
            if(!_active||_loading||_exporting||_refreshingLibrary||_closed)return;
            if(_library.SelectedItem is not ClipEntry entry||entry.FilePath==_clipPath)return;
            if(!ConfirmDiscard())
            {
                _refreshingLibrary=true;
                try{_library.SelectedItem=(_library.ItemsSource as IEnumerable<ClipEntry>)?.FirstOrDefault(c=>c.FilePath==_clipPath);}
                finally{_refreshingLibrary=false;}return;
            }
            _loadTask=LoadClipAsync(entry.FilePath);await _loadTask;
        };
        libraryPanel.Children.Add(_library);
        _library.MouseDoubleClick+=(_,_)=>{if(_ready&&!_loading&&!_exporting&&_clipPath is not null&&!_montageMode)OpenMontageRequested?.Invoke();};
        _libraryPane=StudioCard(libraryPanel);Put(top,_libraryPane,0,0);
        _libraryDivider=Divider(false);Put(top,_libraryDivider,0,1);

        var preview=new Grid();
        preview.RowDefinitions.Add(new(){Height=GridLength.Auto});
        preview.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        preview.RowDefinitions.Add(new(){Height=GridLength.Auto});
        var previewHeader=new DockPanel{Margin=new Thickness(12,9,12,9)};
        _previewBadge=SmallLabel("LECTURE",10);DockPanel.SetDock(_previewBadge,Dock.Right);previewHeader.Children.Add(_previewBadge);
        _title.Text="Sélectionne un clip";_title.FontSize=13;_title.FontWeight=FontWeights.Medium;
        _title.TextTrimming=TextTrimming.CharacterEllipsis;_title.Margin=new Thickness(0,0,10,0);
        previewHeader.Children.Add(_title);Put(preview,previewHeader,0);
        Put(preview,new Border{Background=ColorBrush("#0C0D13"),ClipToBounds=true,Padding=new Thickness(5),Child=_video},1);
        var playback=new StackPanel{Margin=new Thickness(12,5,12,8)};
        _timeline.Minimum=0;_timeline.Maximum=1;_timeline.IsMoveToPointEnabled=true;
        _timeline.PreviewMouseLeftButtonDown+=(_,_)=>{if(_ready&&!_loading&&!_exporting){PausePlayback();_dragging=true;}};
        _timeline.PreviewMouseLeftButtonUp+=(_,_)=>{if(_dragging){_dragging=false;FinishScrub(_timeline.Value);}};
        _timeline.LostMouseCapture+=(_,_)=>{if(_dragging){_dragging=false;FinishScrub(_timeline.Value);}};
        _timeline.ValueChanged+=(_,_)=>{if(!_updatingTimeline&&_ready&&!_loading&&!_exporting){if(_dragging)PreviewScrub(_timeline.Value);else Seek(_timeline.Value);}};
        playback.Children.Add(_timeline);
        var transport=new Grid{Margin=new Thickness(0,3,0,0)};
        transport.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        transport.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        transport.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        _time.FontSize=12;_time.VerticalAlignment=VerticalAlignment.Center;_time.Foreground=ColorBrush("#C8CBD7");transport.Children.Add(_time);
        var controls=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center};
        ConfigureButton(_play,"",(_,_)=>PlayPlayback());IconButton(_play,"\uE768","Lire");_play.Background=_purple;
        ConfigureButton(_pause,"",(_,_)=>PausePlayback());IconButton(_pause,"\uE769","Pause");
        ConfigureButton(_stop,"",(_,_)=>{PausePlayback();Seek(0);});IconButton(_stop,"\uE71A","Arrêter");
        controls.Children.Add(_play);controls.Children.Add(_pause);controls.Children.Add(_stop);Put(transport,controls,0,1);
        _closeClipButton=Glyph("\uE711","Fermer le clip",(_,_)=>{
            if(_loading||_exporting||_closed||!ConfirmDiscard())return;
            ReleaseClip();_library.SelectedItem=null;_status.Text="Sélectionne un clip.";
        });
        _closeClipButton.HorizontalAlignment=HorizontalAlignment.Right;Put(transport,_closeClipButton,0,2);
        playback.Children.Add(transport);Put(preview,playback,2);Put(top,StudioCard(preview),0,2);

        _mixerDivider=Divider(false);Put(top,_mixerDivider,0,3);
        var mixer=new DockPanel{LastChildFill=true};
        var mixHead=new DockPanel{Margin=new Thickness(10,9,10,8)};
        var reset=Glyph("\uE72C","Réinitialiser les volumes",(_,_)=>{if(!_loading&&!_exporting)ResetMix();});
        reset.Margin=new Thickness(0);DockPanel.SetDock(reset,Dock.Right);mixHead.Children.Add(reset);
        mixHead.Children.Add(new TextBlock{Text="Mixeur audio",FontSize=14,FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center});
        DockPanel.SetDock(mixHead,Dock.Top);mixer.Children.Add(mixHead);
        var import=CreateImportButton();import.Background=ColorBrush("#252733");import.Margin=new Thickness(10,6,10,10);
        import.Padding=new Thickness(8,5,8,5);DockPanel.SetDock(import,Dock.Bottom);mixer.Children.Add(import);
        mixer.Children.Add(new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Content=CombinedTracks(),Margin=new Thickness(9,0,9,0)});
        _mixerPane=StudioCard(mixer);Put(top,_mixerPane,0,4);Put(root,top,1);
        _timelineDivider=Divider(true);Put(root,_timelineDivider,2);
        _timelinePane=BuildMontagePanel();Put(root,_timelinePane,3);
        _status.Text="Sélectionne un clip.";_status.Foreground=_muted;_status.FontSize=10;
        _status.TextTrimming=TextTrimming.CharacterEllipsis;_status.Margin=new Thickness(1,6,1,1);
        _status.SetBinding(ToolTipProperty,new Binding("Text"){Source=_status});
        Put(root,_status,4);
        // A finite, stretching grid is measured by the page, not by an outer ScrollViewer.
        // Individual panels handle their own scrolling. Avoid stale ViewportHeight and fixed height.
        Content=root;
        ApplyWorkspaceMode();
    }

    internal void SetMontageMode(bool montage)
    {
        if(_montageMode==montage)return;
        if(_playing)PausePlayback();
        _montageMode=montage;
        ApplyWorkspaceMode();
        UpdateButtons();
    }

    private void ApplyWorkspaceMode()
    {
        if(_workspaceTop is null||_studioRoot is null||_libraryPane is null||_libraryDivider is null||
           _timelinePane is null||_timelineDivider is null||_mixerPane is null||_mixerDivider is null||
           _mixerColumn is null||_mixerDividerColumn is null)return;
        var cols=_workspaceTop.ColumnDefinitions;
        var rows=_studioRoot.RowDefinitions;
        var showLibrary=!_montageMode;
        if(!showLibrary&&cols[0].ActualWidth>=160)_libraryWidth=cols[0].ActualWidth;
        _libraryPane.Visibility=_libraryDivider.Visibility=showLibrary?Visibility.Visible:Visibility.Collapsed;
        cols[0].MinWidth=showLibrary?180:0;
        cols[0].MaxWidth=showLibrary?520:0;
        cols[0].Width=new GridLength(showLibrary?Math.Clamp(_libraryWidth,180,520):0);
        cols[1].Width=new GridLength(showLibrary?9:0);
        cols[2].MinWidth=230;
        bool showMixer=_montageMode&&_mixerVisible;
        _mixerPane.Visibility=_mixerDivider.Visibility=showMixer?Visibility.Visible:Visibility.Collapsed;
        _mixerColumn.MinWidth=showMixer?205:0;
        _mixerColumn.Width=new GridLength(showMixer?Math.Clamp(_mixerWidth,205,380):0);
        _mixerDividerColumn.Width=new GridLength(showMixer?9:0);
        _timelinePane.Visibility=_timelineDivider.Visibility=_montageMode?Visibility.Visible:Visibility.Collapsed;
        rows[1].Height=new GridLength(1.25,GridUnitType.Star);
        rows[2].Height=new GridLength(_montageMode?9:0);
        rows[3].MinHeight=_montageMode?190:0;
        rows[3].Height=_montageMode?new GridLength(1,GridUnitType.Star):new GridLength(0);
        if(_workspaceHeading is not null)_workspaceHeading.Text=_montageMode?"ESPACE DE MONTAGE  /  VIDÉO & AUDIO":"MES MOMENTS  /  BIBLIOTHÈQUE";
        if(_previewBadge is not null)_previewBadge.Text=_montageMode?"APERÇU DU MONTAGE":_montageDirty?"APERÇU DU MONTAGE EN COURS":"LECTURE";
        if(_backLibrary is not null)_backLibrary.Visibility=_montageMode?Visibility.Visible:Visibility.Collapsed;
        if(_openMontage is not null)_openMontage.Visibility=_montageMode?Visibility.Collapsed:Visibility.Visible;
        if(_toggleMixer is not null)_toggleMixer.Visibility=_montageMode?Visibility.Visible:Visibility.Collapsed;
        if(_exportButton is not null)_exportButton.Visibility=_montageMode?Visibility.Visible:Visibility.Collapsed;
        UpdateWorkspaceActions();
    }

    private void UpdateWorkspaceActions()
    {
        if(_openMontage is not null)_openMontage.IsEnabled=_ready&&!_loading&&!_exporting&&!_closed;
        if(_workspaceHeading is not null&&_montageMode&&_clipPath is null)
            _workspaceHeading.Text="Choisis un clip dans Bibliothèque pour commencer.";
        else if(_workspaceHeading is not null&&_montageMode)
            _workspaceHeading.Text="ESPACE DE MONTAGE  /  VIDÉO & AUDIO";
        if(_previewBadge is not null)_previewBadge.Text=_montageMode?"APERÇU DU MONTAGE":_montageDirty?"APERÇU DU MONTAGE EN COURS":"LECTURE";
    }

    private void ToggleMixer()
    {
        if(!_montageMode||_mixerPane is null||_mixerColumn is null||_mixerDividerColumn is null||_mixerDivider is null)return;
        if(_mixerVisible)
        {
            _mixerWidth=Math.Max(205,_mixerColumn.ActualWidth);
            _mixerPane.Visibility=_mixerDivider.Visibility=Visibility.Collapsed;
            _mixerColumn.MinWidth=0;_mixerColumn.Width=new GridLength(0);_mixerDividerColumn.Width=new GridLength(0);
        }
        else
        {
            _mixerColumn.MinWidth=205;_mixerColumn.Width=new GridLength(Math.Clamp(_mixerWidth,205,380));_mixerDividerColumn.Width=new GridLength(9);
            _mixerPane.Visibility=_mixerDivider.Visibility=Visibility.Visible;
        }
        _mixerVisible=!_mixerVisible;
    }

    private Border MakeMixerTrack(string title,double value,double maximum,bool muted,int index,Action<double> change,Action toggle)
    {
        var panel=new StackPanel();
        var top=new DockPanel();
        var mute=Compact("M",muted?"Réactiver la piste":"Couper la piste",(_,_)=>toggle());
        mute.Width=27;mute.MinHeight=24;mute.Padding=new Thickness(2);mute.Margin=new Thickness(0);
        mute.Background=ColorBrush(muted?"#66364B":"#30323F");DockPanel.SetDock(mute,Dock.Right);top.Children.Add(mute);
        string[] colors=["#7FAEC4","#A598EF","#79D1B0","#B79AF2"];
        var mark=new Border{Width=3,Height=18,Background=ColorBrush(colors[index%colors.Length]),CornerRadius=new CornerRadius(2),Margin=new Thickness(0,0,8,0)};
        DockPanel.SetDock(mark,Dock.Left);top.Children.Add(mark);
        top.Children.Add(new TextBlock{Text=title,ToolTip=title,FontSize=12,FontWeight=FontWeights.Medium,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center});
        panel.Children.Add(top);
        var bottom=new DockPanel{Margin=new Thickness(0,6,0,0)};
        var number=SmallLabel($"{value:0}%",10);number.Width=37;number.TextAlignment=TextAlignment.Right;
        DockPanel.SetDock(number,Dock.Right);bottom.Children.Add(number);
        var slider=new Slider{Minimum=0,Maximum=maximum,Value=value,IsEnabled=!muted,Margin=new Thickness(4,0,4,0),VerticalAlignment=VerticalAlignment.Center};
        slider.ValueChanged+=(_,_)=>{number.Text=$"{slider.Value:0}%";change(slider.Value);};
        bottom.Children.Add(slider);panel.Children.Add(bottom);
        return new Border{Child=panel,Background=StudioPanel,BorderBrush=StudioLine,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(7),Padding=new Thickness(9,7,9,7),Margin=new Thickness(0,0,0,7)};
    }
}

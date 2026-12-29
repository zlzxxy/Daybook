using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Daybook;

public partial class MainWindow : Window
{
    readonly Journal journal;
    readonly GitHub hub;
    readonly CancellationTokenSource lifetime = new();
    readonly DispatcherTimer clock = new() { Interval = TimeSpan.FromSeconds(10) };
    readonly CultureInfo zh = CultureInfo.GetCultureInfo("zh-CN");
    DateOnly today = DateOnly.FromDateTime(DateTime.Now);
    DateOnly selection;
    DateOnly month;
    Guid? editing;
    string category = Journal.Categories[0];
    DateOnly? submitting;
    readonly Dictionary<DateOnly, string> problems = new();
    bool exiting;
    static readonly string[] ColorsByTag = ["#126650", "#3564A3", "#965702", "#AD5432", "#7250A3"];
    static readonly string[] Tints = ["#DFF1E9", "#E5EFFD", "#FDF0D8", "#FCE9DF", "#F1EAFB"];
    static SolidColorBrush Paint(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }
    static TextBlock Label(string text, double size = 14, string color = "#203C32", bool bold = false) =>
        new() { Text = text, FontSize = size, Foreground = Paint(color), VerticalAlignment = VerticalAlignment.Center,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal };
    static TextBlock IconLabel(string glyph, double size = 15) =>
        new() { Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = size,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    static void ShowPart(UIElement element, bool visible) => element.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;

    internal MainWindow(Journal journal, GitHub? hub = null)
    {
        this.journal = journal;
        this.hub = hub ?? new GitHub(System.IO.Path.Combine(journal.Root, "..", "connection.dat"));
        InitializeComponent();
        var area = SystemParameters.WorkArea;
        if (area.Width < MinWidth || area.Height < MinHeight)
        {
            var scale = Math.Min(area.Width / MinWidth, area.Height / MinHeight);
            Frame.LayoutTransform = new ScaleTransform(scale, scale);
            MinWidth = Math.Floor(MinWidth * scale);
        }
        MinHeight = Math.Min(MinHeight, area.Height);
        MaxHeight = area.Height;
        Height = Math.Min(area.Height, Height);
        Width = Math.Min(area.Width, Width);
        today = DateOnly.FromDateTime(DateTime.Now);
        selection = today;
        month = new DateOnly(today.Year, today.Month, 1);
        foreach (var c in "一二三四五六日")
        {
            var label = Label(c.ToString(), 12, "#718479");
            label.HorizontalAlignment = HorizontalAlignment.Center;
            WeekGrid.Children.Add(label);
        }
        for (int i = 0; i < Journal.Categories.Length; i++)
        {
            var button = new Button { Padding = new Thickness(10,6,10,6), Margin = new Thickness(0,0,5,0),
                Content = Journal.Categories[i], FontSize = 13, ToolTip = "分类 · " + Journal.Categories[i] };
            button.Click += (_,_) => { category = (string)button.Content; DrawCategories(); DrawStatus(); Editor.Focus(); };
            Categories.Children.Add(button);
        }
        DrawCategories();
        DrawDay();
        clock.Tick += (_,_) => {
            var now = DateOnly.FromDateTime(DateTime.Now);
            if (today != now)
            {
                var follow = today == selection && !Dirty() && editing == null && !Overlay.IsVisible &&
                    (!this.hub.Connected || !Current(selection).Pending) && submitting == null;
                today = now;
                if (follow) SelectDate(today);
                else DrawDay();
            }
        };
        Loaded += (_,_) => {
            Editor.Focus();
            clock.Start();
        };
    }

    void DrawCategories()
    {
        for (int i=0; i<Categories.Children.Count; i++)
        {
            var b = (Button)Categories.Children[i];
            bool on = category == Journal.Categories[i];
            b.Background = Paint(on ? Tints[i] : "#F4F6F5");
            b.Foreground = Paint(on ? ColorsByTag[i] : "#566B62");
            b.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
        }
    }

    void DrawCalendar()
    {
        MonthHeading.Text = month.ToString("yyyy 年 M 月", zh);
        DaysGrid.Children.Clear();
        int offset = ((int)month.DayOfWeek + 6) % 7;
        for (int i=0; i<42; i++)
        {
            int number = month.DayNumber + i - offset;
            if (number < 0 || number > DateOnly.MaxValue.DayNumber) { DaysGrid.Children.Add(new Border()); continue; }
            var d = DateOnly.FromDayNumber(number);
            bool chosen = d == selection, inMonth = d.Month == month.Month;
            var day = Current(d);
            bool pending = hub.Connected && day.Pending;
            var grid = new Grid { Width=29, Height=31 };
            var text = Label(d.Day.ToString(), 14, chosen ? "#FFFFFF" : d==today ? "#106853" : inMonth ? "#274339" : "#A6B7AE", chosen || d==today);
            text.FontFamily = new FontFamily("Segoe UI");
            text.HorizontalAlignment = HorizontalAlignment.Center;
            text.Margin = new Thickness(0,0,0,2);
            grid.Children.Add(text);
            if (day.Entries.Count > 0 || pending)
                grid.Children.Add(new Ellipse { Width=4, Height=4, Margin=new Thickness(0,0,0,3),
                    Fill=Paint(pending ? (chosen ? "#FFDD87" : "#C7821D") : chosen ? "#CBFFDD" : inMonth ? "#268669" : "#94B7AA"), VerticalAlignment=VerticalAlignment.Bottom });
            var cell = new Button { Content=grid, Padding=new Thickness(0), Width=30, Height=32, Tag=d,
                Background=Paint(chosen ? "#106853" : d==today ? "#D9ECE2" : "#00FFFFFF"),
                ToolTip=$"{d:yyyy-MM-dd}  ·  {day.Entries.Count} 条记录" + (pending ? "  ·  待提交" : hub.Connected && day.Sha!=null ? "  ·  已提交" : "") };
            cell.Click += (_,_) => SelectDate(d);
            DaysGrid.Children.Add(cell);
        }
        var list = journal.Days.Where(d=> d.Date.Month == month.Month && d.Date.Year == month.Year && d.Entries.Count > 0).ToList();
        DaysCount.Text = list.Count.ToString();
        EntryCount.Text = list.Sum(d=>d.Entries.Count).ToString();
    }

    void DrawDay(Guid? highlight = null)
    {
        DrawCalendar();
        Heading.Text = selection.ToString(selection.Year == today.Year ? "M 月 d 日" : "yyyy 年 M 月 d 日", zh);
        WeekDay.Text = selection.ToString("dddd", zh);
        RelativeDay.Text = (selection.DayNumber-today.DayNumber) switch { 0 => "今天", -1 => "昨天", 1 => "明天", _ => "" };
        ShowPart(DayBadge, RelativeDay.Text != "");
        Hint.Text = selection == today ? "今天，有什么想记下来的？" : "这一天，有什么想记下来的？";
        EmptyText.Text = selection == today ? "今天还没有笔记" : "这一天还没有笔记";
        var items = journal.Get(selection).Entries;
        if (items.Count == 0 && hub.Connected && Current(selection).Pending) EmptyText.Text = "当天记录已在本机清空";
        EmptyHelp.Text = items.Count == 0 && hub.Connected && Current(selection).Pending
            ? "提交当天后，仓库里的对应文件也会删除" : hub.Connected ? "按 Ctrl + Enter 保存笔记，写完后一次提交" : "写下第一条笔记，按 Ctrl + Enter 保存到本机";
        Count.Text = items.Count.ToString();
        ShowPart(Empty, items.Count == 0);
        Rows.Children.Clear();
        Scroll.ScrollToTop();
        foreach (var e in items)
        {
            var row = BuildRow(e, highlight == e.Id);
            Rows.Children.Add(row);
            if (highlight == e.Id) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => row.BringIntoView());
        }
        DrawStatus();
    }

    Border BuildRow(Entry e, bool selected)
    {
        var grid = new Grid { Margin=new Thickness(1,14,0,14) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(63) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(68) });
        int i = Array.IndexOf(Journal.Categories, e.Category);
        var tag = new Border { Background=Paint(Tints[i]), CornerRadius=new CornerRadius(6), Padding=new Thickness(9,3,9,3),
            Child=Label(e.Category,12,ColorsByTag[i],true), HorizontalAlignment=HorizontalAlignment.Left,
            VerticalAlignment=VerticalAlignment.Top, Margin=new Thickness(0,3,0,0) };
        grid.Children.Add(tag);
        var text = new TextBox { IsReadOnly=true, Text=e.Body.ReplaceLineEndings("\r\n"), TextWrapping=TextWrapping.Wrap,
            IsReadOnlyCaretVisible=false, Margin=new Thickness(-2,2,9,0), FontSize=15, IsTabStop=false, Cursor=Cursors.IBeam };
        TextBlock.SetLineHeight(text,25);
        text.PreviewMouseWheel += (_,a) => { Scroll.ScrollToVerticalOffset(Scroll.VerticalOffset - a.Delta * .6); a.Handled=true; };
        Grid.SetColumn(text,1);
        grid.Children.Add(text);
        var actions = new StackPanel { Orientation=Orientation.Horizontal, VerticalAlignment=VerticalAlignment.Top };
        var edit = new Button { Content=IconLabel("\uE70F"), Style=(Style)FindResource("Tiny"), ToolTip="编辑" };
        var delete = new Button { Content=IconLabel("\uE74D"), Style=(Style)FindResource("Tiny"), ToolTip="删除", Margin=new Thickness(6,0,0,0) };
        edit.Click += (_,_) => BeginEdit(e);
        delete.Click += (_,_) => RemoveEntry(e);
        actions.Children.Add(edit); actions.Children.Add(delete);
        Grid.SetColumn(actions,2);
        grid.Children.Add(actions);
        return new Border { BorderBrush=Paint("#E7EEE9"), BorderThickness=new Thickness(0,0,0,1), Child=grid,
            Background=selected ? Paint("#F1F8F3") : Brushes.Transparent };
    }

    bool Dirty()
    {
        if (editing == null) return !string.IsNullOrWhiteSpace(Editor.Text);
        var e = journal.Get(selection).Entries.FirstOrDefault(x=>x.Id == editing);
        return e!=null && (e.Category != category || e.Body != Editor.Text.Trim().ReplaceLineEndings("\n"));
    }
    bool CanLeave()
    {
        if (!Dirty()) return true;
        var answer = MessageBox.Show(this, $"将 {selection:M 月 d 日} 的输入保存到本机吗？\n选择“否”将放弃本次输入。",
            Title, MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Cancel);
        return answer == MessageBoxResult.No || (answer == MessageBoxResult.Yes && SaveEditor());
    }
    void SelectDate(DateOnly date, Guid? highlight = null)
    {
        if (date != selection)
        {
            if (!CanLeave()) return;
            ResetEditor();
            selection = date;
        }
        month = new DateOnly(date.Year, date.Month, 1);
        DrawDay(highlight);
        Editor.Focus();
    }
    void PreviousMonth(object sender, RoutedEventArgs e)
    {
        if (month.Year == 1 && month.Month == 1) return;
        month = month.AddMonths(-1); DrawCalendar();
    }
    void NextMonth(object sender, RoutedEventArgs e)
    {
        if (month.Year == 9999 && month.Month == 12) return;
        month = month.AddMonths(1); DrawCalendar();
    }
    void JumpToday(object sender, RoutedEventArgs e) => SelectDate(today);

    void BeginEdit(Entry e)
    {
        if (e.Id == editing || !CanLeave()) return;
        editing = e.Id;
        Editor.Text = e.Body.ReplaceLineEndings("\r\n");
        Editor.CaretIndex = Editor.Text.Length;
        category = e.Category;
        DrawCategories();
        SaveIcon.Text = "\uE73E";
        SaveText.Text = "保存修改";
        ShowPart(EditBand,true);
        DrawStatus();
        Editor.Focus();
    }
    void CancelEdit(object sender, RoutedEventArgs e)
    {
        if (!CanLeave()) return;
        ResetEditor(); Editor.Focus();
    }
    void ResetEditor(bool keepCategory = false)
    {
        editing = null;
        Editor.Clear(); Editor.IsUndoEnabled = false; Editor.IsUndoEnabled = true;
        if (!keepCategory)
        {
            category = Journal.Categories[0];
            DrawCategories();
        }
        ShowPart(EditBand,false);
        ShowPart(Warning,false);
        SaveIcon.Text = "\uE710";
        SaveText.Text = "保存笔记";
        DrawStatus();
    }
    void InputChanged(object sender, TextChangedEventArgs e)
    {
        ShowPart(Hint, Editor.Text.Length == 0);
        ShowPart(Warning, false);
        if (SubmitButton != null) DrawStatus();
    }
    void FocusChanged(object sender, KeyboardFocusChangedEventArgs e) =>
        EditorFrame.BorderBrush=Paint(Editor.IsKeyboardFocusWithin ? "#7EBAA3" : "#CDDDD5");
    void Warn(string text)
    {
        Warning.Text=text;
        ShowPart(Warning,true);
        Editor.Focus();
    }
    bool SaveEditor()
    {
        try { journal.Save(selection, editing, category, Editor.Text); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            Warn(ex is ArgumentException or InvalidOperationException ? ex.Message : "无法写入本机。请检查磁盘空间和文件夹权限，内容已保留在输入框中。");
            return false;
        }
        ResetEditor(keepCategory: true);
        AfterChange();
        return true;
    }
    void SaveClicked(object sender, RoutedEventArgs e) => SaveEditor();
    void RemoveEntry(Entry entry)
    {
        if (MessageBox.Show(this,hub.Connected ? "从本机删除这条笔记？\n只有点“提交当天”才会更新 GitHub 上的文件。" : "确定从本机删除这条笔记吗？", Title,
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        try { journal.Delete(selection, entry.Id); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Warn("本地文件无法写入，未删除记录。"); return; }
        if (editing == entry.Id) ResetEditor();
        AfterChange();
    }
    void AfterChange()
    {
        month = new DateOnly(selection.Year,selection.Month,1);
        DrawDay();
        if (editing == null) Scroll.ScrollToEnd();
        Editor.Focus();
    }
}

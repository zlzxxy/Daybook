using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Daybook;

public partial class MainWindow
{
    Day Current(DateOnly date) => hub.Connected ? journal.Get(date).ForTarget(hub.Target) : journal.Get(date);

    async void SubmitClick(object sender, RoutedEventArgs e)
    {
        if (!hub.Connected) ExportNotes(false);
        else await SubmitDay();
    }

    internal async Task SubmitDay()
    {
        if (!hub.Connected || connecting || exiting || submitting != null || closing) return;
        if (Dirty() && !SaveEditor()) return;
        // Freeze the chosen day's contents before any network I/O. Later edits remain drafts.
        var sent = Current(selection);
        if (!sent.Pending) return;
        if (sent.Entries.Count == 0 && MessageBox.Show(this,
            $"提交后将删除 GitHub 上 {sent.Date:yyyy-MM-dd} 的记录文件。确定继续吗？\nGit 历史中仍可能保留旧内容。",
            Title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        submitting = sent.Date;
        problems.Remove(sent.Date);
        DrawStatus();
        var token = lifetime.Token;
        try
        {
            await hub.Verify(token);
            await new Uploader(journal, hub).Upload(sent,token);
        }
        catch (SyncProblem ex) { problems[sent.Date] = ex.Message; }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            problems[sent.Date] = "暂时无法确认 GitHub 的提交结果。网络恢复后请再点一次“提交当天”。";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            problems[sent.Date] = "无法更新本地提交状态，请检查磁盘空间和文件权限。";
        }
        catch (Exception) { problems[sent.Date] = "未能确认提交结果，请检查 GitHub 授权状态和 GitHub 连接。"; }
        finally
        {
            submitting = null;
            if (!exiting)
            {
                DrawCalendar();
                DrawStatus();
            }
        }
    }

    void DrawStatus()
    {
        var day = Current(selection);
        var writing = Dirty();
        var busy = submitting == selection;
        var problem = problems.GetValueOrDefault(selection);
        var ready = day.Pending || writing;
        string text, info, glyph, color;
        StorageSummary.Text = hub.Connected ? hub.Repository : "仅保存在本机";
        if (!hub.Connected)
        {
            text = writing ? "编辑中" : day.Entries.Count > 0 ? "已保存到本机" : "本地笔记";
            info = "无需注册也可使用全部本地功能。可选连接自己的私有仓库，只有点击“提交当天”才会上传所选日期的笔记。";
            glyph = writing ? "\uE70F" : "\uE73E";
            color = "#547668";
        }
        else if (busy)
        {
            (text, info, glyph, color) = ("正在提交…", "正在提交所选日期的总结。此后添加或修改的内容只保存在本机。", "\uE895", "#396D88");
        }
        else if (problem != null && day.Pending)
        {
            (text, info, glyph, color) = ("提交未确认 · 已存本机", problem, "\uE7BA", "#9C5719");
        }
        else if (writing)
        {
            (text, info, glyph, color) = ("编辑中", "点“保存笔记”保存到本机，或点“提交当天”把输入框中的内容一并提交。", "\uE70F", "#62756F");
        }
        else if (day.Pending)
        {
            (text, info, glyph, color) = ("已存本机 · 待提交", "当前日期有未提交的内容。新增、修改和删除会在你提交时一次更新。", "\uE74E", "#935D11");
        }
        else if (day.Sha != null)
        {
            (text, info, glyph, color) = ("已提交至 GitHub", "当天记录已经提交。后续修改需要你再次点击“提交当天”。", "\uE73E", "#23745A");
        }
        else (text, info, glyph, color) = ("暂无待提交内容", "可以逐条添加记录，写完当天总结后统一提交。", "\uE8A5", "#62756F");
        StatusIcon.Text = glyph;
        Status.Text = text;
        StatusButton.Foreground = Paint(color);
        StatusButton.ToolTip = info;
        if (hub.Connected)
        {
            SubmitButton.IsEnabled = submitting == null && !connecting && ready;
            SubmitText.Text = busy ? "提交中…" : "提交当天";
            SubmitIcon.Text = busy ? "\uE895" : "\uE898";
            SubmitButton.ToolTip = submitting != null ? $"正在提交 {submitting:yyyy-MM-dd} 的笔记" :
                !ready ? "当天没有需要提交的更改" :
                $"将 {selection:yyyy-MM-dd} 的全部笔记和当前输入一起提交到 {hub.Repository}";
        }
        else
        {
            SubmitButton.IsEnabled = day.Entries.Count > 0 || writing;
            SubmitText.Text = "导出当天";
            SubmitIcon.Text = "\uE896";
            SubmitButton.ToolTip = "保存当前输入并导出当天的 Markdown 文件";
        }
        SyncDescription.Text = hub.Connected ? $"{hub.Repository}   ·   {info}" : info;
        SyncDescription.Foreground = Paint(color);
        if (Overlay.Visibility == Visibility.Visible && SyncPanel.Visibility == Visibility.Visible)
            DrawConnection();
    }

    void Panel(bool search)
    {
        ShowPart(Overlay,true);
        ShowPart(SyncPanel,!search);
        ShowPart(SearchPanel,search);
        PanelHeading.Text=search ? "搜索全部笔记" : "存储与导出";
        KeyboardNavigation.SetTabNavigation(Overlay,KeyboardNavigationMode.Cycle);
        if (search) { SearchBox.Clear(); RefreshSearch(); SearchBox.Focus(); }
        else { DrawStatus(); BackButton.Focus(); }
    }
    void ShowSearch(object sender, RoutedEventArgs e) => Panel(true);
    void ShowSync(object sender, RoutedEventArgs e) => Panel(false);
    void HidePanel(object? sender, RoutedEventArgs? e)
    {
        if (connecting) return;
        TokenInput.Clear();
        ShowPart(ConnectError,false);
        ShowPart(Overlay,false);
        Editor.Focus();
    }
    void Dismiss(object sender, MouseButtonEventArgs e) => HidePanel(sender,e);
    void SearchChanged(object sender, TextChangedEventArgs e) => RefreshSearch();
    void RefreshSearch()
    {
        ShowPart(SearchHint,SearchBox.Text.Length==0);
        Results.Children.Clear();
        var term = SearchBox.Text.Trim();
        var hits = journal.Search(term).Take(101).ToList();
        SearchSummary.Text = hits.Count == 0 ? (term=="" ? "本机还没有记录" : "没有符合条件的记录") :
            hits.Count>100 ? "显示最近 100 条，请输入更具体的关键词" : $"共 {hits.Count} 条记录";
        foreach (var (date, entry) in hits.Take(100))
        {
            var stack = new StackPanel();
            stack.Children.Add(Label($"{date:yyyy-MM-dd}  ·  {entry.Category}",12,"#36775D"));
            var body = Label(entry.Body.ReplaceLineEndings(" "),14);
            body.TextTrimming=TextTrimming.CharacterEllipsis;
            body.Margin=new Thickness(0,4,0,0);
            stack.Children.Add(body);
            var button = new Button { Content=stack, HorizontalContentAlignment=HorizontalAlignment.Stretch,
                Padding=new Thickness(10,10,10,10), Margin=new Thickness(0,0,7,1) };
            button.Click += (_,_) => { HidePanel(null,null); SelectDate(date,entry.Id); };
            Results.Children.Add(button);
        }
    }
    void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key==Key.Escape)
        {
            if (Overlay.IsVisible) HidePanel(null,null);
            else if (editing != null) CancelEdit(this,e);
            e.Handled=true;
            return;
        }
        if (Overlay.IsVisible)
        {
            if (e.Key==Key.Return && SearchBox.IsKeyboardFocused && Results.Children.Count>0)
            {
                ((Button)Results.Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                e.Handled=true;
            }
            return;
        }
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        switch (e.Key)
        {
            case Key.S: case Key.Return: e.Handled=true; SaveEditor(); break;
            case Key.T: e.Handled=true; SelectDate(today); break;
            case Key.K: case Key.F: e.Handled=true; Panel(true); break;
        }
    }
    void OpenTarget(string value)
    {
        try { Process.Start(new ProcessStartInfo(value) { UseShellExecute=true }); }
        catch (Exception) { MessageBox.Show(this,"无法打开以下位置，请手动访问。\n"+value,Title); }
    }
    void OpenFolder(object sender, RoutedEventArgs e) => OpenTarget(journal.Root);
    void OpenRepository(object sender, RoutedEventArgs e) { if (hub.Connected) OpenTarget(hub.Site); }
    void MinimizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void MaximizeClick(object sender, RoutedEventArgs e) => WindowState =
        WindowState==WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    void CloseClick(object sender, RoutedEventArgs e) => Close();
    void OnState(object? sender, EventArgs e)
    {
        if (Frame==null) return;
        bool max = WindowState==WindowState.Maximized;
        MaxBtn.Content = max ? "\uE923" : "\uE922";
        Frame.Margin = new Thickness(max ? SystemParameters.WindowResizeBorderThickness.Left + 4 : 0);
    }
    bool closing;
    void OnClosing(object? sender, CancelEventArgs e)
    {
        if (exiting) return;
        if (closing) { e.Cancel = true; return; }
        closing = true;
        if (submitting != null && MessageBox.Show(this,
            "当天的提交尚未完成。现在关闭可能无法确认结果，已保存的记录会留在本机。\n确定关闭吗？",
            Title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
        {
            closing=false;
            e.Cancel=true;
            return;
        }
        if (!CanLeave()) { closing=false; e.Cancel=true; return; }
        exiting = true;
        clock.Stop();
        lifetime.Cancel();
        hub.Dispose();
    }
}

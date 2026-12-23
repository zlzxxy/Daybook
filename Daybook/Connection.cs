using System.Windows;

namespace Daybook;

public partial class MainWindow
{
    bool connecting;

    void DrawConnection()
    {
        bool online = hub.Connected;
        ConnectionBadge.Text = online ? "已配置" : "可选";
        ShowPart(SetupPanel,!online);
        ShowPart(OpenLink, online);
        ShowPart(DisconnectButton,online || hub.RestoreFailed);
        ShowPart(ConnectButton,!online);
        DisconnectButton.IsEnabled = submitting == null && !connecting;
        ConnectButton.IsEnabled = !connecting;
        ConnectButton.Content = connecting ? "验证中…" : "验证并连接";
        SetupPanel.IsEnabled = !connecting;
        BackButton.IsEnabled = !connecting;
        if (!online)
        {
            SyncDetail.Text = hub.RestoreFailed ? "无法读取上次保存的连接，可重新授权。笔记仍在本机。" :
                "选用 GitHub 时，请先创建私有仓库。连接时只验证权限，不会上传笔记。";
            return;
        }
        var drafts = journal.Days.Select(day => day.ForTarget(hub.Target))
            .Where(day => day.Pending).OrderByDescending(day=>day.Date).Take(4).ToList();
        SyncDetail.Text = drafts.Count == 0 ? "本地保存后，按天手动提交。Git 历史中可能保留旧内容。" :
            "待提交日期  " + string.Join("、", drafts.Take(3).Select(d=>d.Date.ToString("yyyy-MM-dd"))) +
            (drafts.Count > 3 ? "…" : "");
    }

    void GuideClick(object sender, RoutedEventArgs e) =>
        OpenTarget("https://github.com/zlzxxy/Daybook/blob/main/docs/github.md");

    void ConnectionError(string message)
    {
        ConnectError.Text = message;
        ShowPart(ConnectError,true);
    }

    async void ConnectClick(object sender, RoutedEventArgs e)
    {
        if (connecting || submitting != null || hub.Connected) return;
        connecting = true;
        ShowPart(ConnectError,false);
        DrawConnection();
        try
        {
            await hub.Connect(RepoInput.Text, TokenInput.Password, Remember.IsChecked == true, lifetime.Token);
            TokenInput.Clear();
            problems.Clear();
        }
        catch (SyncProblem ex) { ConnectionError(ex.Message); }
        catch (OperationCanceledException) { if (!exiting) ConnectionError("连接超时，请稍后重试。"); }
        catch (Exception) { ConnectionError("连接失败，请检查网络和保存权限，或取消记住连接后再试。"); }
        finally
        {
            connecting = false;
            if (!exiting) DrawDay();
        }
    }

    void DisconnectClick(object sender, RoutedEventArgs e)
    {
        if (submitting != null || connecting) return;
        try
        {
            hub.Disconnect();
            TokenInput.Clear();
            RepoInput.Clear();
            Remember.IsChecked = false;
            problems.Clear();
            ShowPart(ConnectError,false);
            DrawDay();
        }
        catch (Exception) { ConnectionError("无法移除已保存的连接，请检查文件夹权限。"); }
    }
}

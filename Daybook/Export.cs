using System.IO;
using System.IO.Compression;
using System.Text;
using System.Windows;
using Microsoft.Win32;

namespace Daybook;

internal static class Export
{
    // Finish creating an export before replacing an existing destination.
    public static void Save(string target, IEnumerable<Day> days, bool archive)
    {
        string temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var selected = days.Where(d => d.Entries.Count > 0).OrderBy(d => d.Date).ToArray();
            if (selected.Length == 0) throw new InvalidOperationException("没有可导出的笔记。");
            if (!archive)
                File.WriteAllText(temp, selected.Single().Markdown()!, new UTF8Encoding(false));
            else
            {
                using var zip = ZipFile.Open(temp, ZipArchiveMode.Create);
                foreach (var day in selected)
                {
                    var file = zip.CreateEntry(day.PathOnGitHub, CompressionLevel.Optimal);
                    using var writer = new StreamWriter(file.Open(), new UTF8Encoding(false));
                    writer.Write(day.Markdown());
                }
            }
            File.Move(temp, target, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}

public partial class MainWindow
{
    void ExportDay(object sender, RoutedEventArgs args) => ExportNotes(false);
    void ExportBook(object sender, RoutedEventArgs args) => ExportNotes(true);
    void ExportNotes(bool all)
    {
        if (Dirty() && !SaveEditor()) { HidePanel(null,null); return; }
        var date = selection;
        if (all ? !journal.Days.Any(d => d.Entries.Count > 0) : journal.Get(date).Entries.Count == 0)
        {
            MessageBox.Show(this,"还没有可导出的笔记。",Title);
            return;
        }
        var dialog = new SaveFileDialog {
            Filter = all ? "ZIP 压缩包 (*.zip)|*.zip" : "Markdown 文档 (*.md)|*.md",
            FileName = all ? $"Daybook-{DateTime.Today:yyyy-MM-dd}.zip" : $"{date:yyyy-MM-dd}.md",
            Title = all ? "导出全部笔记" : "导出当天笔记",
            AddExtension = true, OverwritePrompt = true
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            Export.Save(dialog.FileName, all ? journal.Days : [journal.Get(date)], all);
            HidePanel(null,null);
            MessageBox.Show(this,"已导出到\n"+dialog.FileName,Title);
        }
        catch (Exception) { MessageBox.Show(this,"导出失败，请检查目标文件夹的权限和可用空间。",Title); }
    }
}

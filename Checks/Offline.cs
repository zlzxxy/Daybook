using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Daybook;

internal static partial class Program
{
    static void Check(bool condition, string label)
    {
        if (!condition) throw new Exception(label);
        Console.WriteLine("PASS  " + label);
    }
    sealed class FakeServer : HttpMessageHandler
    {
        public readonly Dictionary<string,string> Files = new();
        public bool Offline, MakePublic, DropResponse;
        public Action? OnWrite;
        public int Writes, Requests;
        public int RepositoryId = 70314;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken token)
        {
            Requests++;
            if (Offline) throw new HttpRequestException("Simulated interruption");
            HttpResponseMessage Json(object body) => new(HttpStatusCode.OK) { Content=new StringContent(JsonSerializer.Serialize(body)) };
            var url = req.RequestUri!;
            if (url.AbsolutePath=="/user") return Json(new { login="example" });
            if (url.Host!="api.github.com" || !url.AbsolutePath.StartsWith("/repos/example/notebook") ||
                req.Headers.Authorization?.Parameter!="fake") throw new Exception("Unexpected request");
            if (!url.AbsolutePath.Contains("/contents/"))
                return Json(new { id=RepositoryId, full_name="example/notebook", @private=!MakePublic, default_branch="main",permissions=new {push=true} });
            var path=url.AbsolutePath.Split("/contents/")[1];
            Files.TryGetValue(path,out string? old);
            if (req.Method==HttpMethod.Get)
                return old == null ? new HttpResponseMessage(HttpStatusCode.NotFound) : Json(new {
                    type="file",sha=GitHub.Blob(old), encoding="base64", content=Convert.ToBase64String(Encoding.UTF8.GetBytes(old)) });
            var data = JsonSerializer.Deserialize<Dictionary<string,string>>(await req.Content!.ReadAsStringAsync(token))!;
            if ((old!=null && data.GetValueOrDefault("sha")!=GitHub.Blob(old)) || (old==null && data.ContainsKey("sha")))
                return new HttpResponseMessage(HttpStatusCode.Conflict);
            Writes++;
            if (req.Method==HttpMethod.Delete) { Files.Remove(path); return Json(new{ }); }
            var body=Encoding.UTF8.GetString(Convert.FromBase64String(data["content"]));
            Files[path]=body;
            OnWrite?.Invoke();
            if (DropResponse) throw new HttpRequestException("Simulated dropped response");
            return Json(new { content=new {sha=GitHub.Blob(body)} });
        }
    }

    static void Snapshot(MainWindow w, string file, int width=1060, int height=733)
    {
        var root=w.Frame;
        root.Measure(new Size(width,height));
        root.Arrange(new Rect(0,0,width,height));
        root.UpdateLayout();
        var b = new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
        var drawing=new DrawingVisual();
        using (var dc = drawing.RenderOpen()) dc.DrawRectangle(Brushes.White,null,new Rect(0,0,width,height));
        b.Render(drawing);
        b.Render(root);
        using var f=File.Create(file);
        var png=new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(b));
        png.Save(f);
    }
    static void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    static void Idle()
    {
        var frame=new DispatcherFrame();
        var timer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(850) };
        timer.Tick += (_,_)=>{timer.Stop(); frame.Continue=false;};
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    static GitHub Linked(FakeServer handler)
    {
        var hub = new GitHub(handler:handler);
        hub.Connect("example/notebook","fake",false,CancellationToken.None).GetAwaiter().GetResult();
        handler.Requests=0;
        return hub;
    }

    static void CheckCategoryRetention(string root)
    {
        var folder = Path.Combine(root, "category-" + Guid.NewGuid().ToString("N"));
        var notes = new Journal(folder);
        var server = new FakeServer();
        var window = new MainWindow(notes, new GitHub(handler: server));
        var date = DateOnly.FromDateTime(DateTime.Today);
        Button Category(string label) => window.Categories.Children.Cast<Button>()
            .Single(b => (string)b.Content == label);
        void Save(string text)
        {
            window.Editor.Text = text;
            Click(window.SaveButton);
        }

        Click(Category("学习"));
        Save("整理笔记");
        Save("复习第二章");
        Check(notes.Get(date).Entries.Select(e => e.Category).SequenceEqual(["学习", "学习"]),
            "Two consecutive saves keep the selected study category");
        Check(window.Editor.Text.Length == 0 && Category("学习").FontWeight == FontWeights.SemiBold,
            "Saving clears the text and keeps the category highlighted");
        Snapshot(window, Path.Combine(root, "study.png"));

        Click(Category("工作"));
        Save("准备会议");
        Save("发送会议纪要");
        Check(new Journal(folder).Get(date).Entries.Select(e => e.Category)
            .SequenceEqual(["学习", "学习", "工作", "工作"]),
            "Changing categories applies to subsequent saves only, including on disk");
        Click(Category("日常"));
        Save("买菜");
        Check(notes.Get(date).Entries.Last().Category == "日常" && server.Requests == 0,
            "Manually returning to daily works without any upload");
        window.Close();
    }

    static void RunOffline(string root)
    {
        var folder=Path.Combine(root,"test-"+Guid.NewGuid().ToString("N"));
        var journal=new Journal(folder);
        var app = new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
        CheckCategoryRetention(root);
        var service = new FakeServer();
        var github = Linked(service);
        var w = new MainWindow(journal,github);
        var date=DateOnly.FromDateTime(DateTime.Today);
        var path=journal.Get(date).PathOnGitHub;
        var other=date.Day > 1 ? date.AddDays(-1) : date.AddDays(1);
        var activeFile=Path.Combine(folder,$"{date:yyyy-MM-dd}.json");
        void Select(DateOnly d) => Click(w.DaysGrid.Children.Cast<Button>().Single(x=>(DateOnly)x.Tag==d));
        void Add(string body, int category=0)
        {
            w.Editor.Text=body;
            Click((Button)w.Categories.Children[category]);
            Click(w.SaveButton);
        }
        void Submit() => Click(w.SubmitButton);
        w.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        Check(!w.SubmitButton.IsEnabled && service.Requests==0,"Startup has no network requests");
        Snapshot(w, Path.Combine(root,"empty.png"));
        Add("  \r\n");
        Check(!journal.Days.Any() && w.Warning.Visibility==Visibility.Visible,"Empty input rejected");
        Add("完成了第二章的习题，整理了三道错题。\r\n明天记得复习。",1);
        Add("沿着河边跑了 5 公里。",3);
        Add("练了半小时吉他，新学了一段前奏。",4);
        Idle();
        Check(journal.Get(date).Entries.Count==3 && w.Rows.Children.Count==3 && service.Requests==0,"Adding multiple records stays local past the previous debounce");
        Check(w.Status.Text.Contains("待提交") && w.SubmitButton.IsEnabled,"Draft status and manual submit button");
        Check(!File.ReadAllText(activeFile).Contains("Created") && !File.ReadAllText(activeFile).Contains("Uploaded"),"New local records have no timestamps");
        Snapshot(w,Path.Combine(root,"filled.png"));
        Snapshot(w,Path.Combine(root,"small.png"),920,630);
        Select(other);
        Add("另一天的草稿");
        Select(date);
        Check(journal.Drafts.Count()==2 && service.Requests==0,"Switching dates leaves all drafts local");
        w.Close();
        Check(service.Requests==0,"Closing never submits");
        journal = new Journal(folder);
        github = Linked(service);
        w = new MainWindow(journal,github);
        w.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        Idle();
        Check(service.Requests==0 && w.Rows.Children.Count==3 && journal.Drafts.Count()==2,"Restart restores unsent days without network");
        w.Editor.Text="最后一条总结 📝";
        Snapshot(w,Path.Combine(root,"typing.png"));
        Submit();
        Check(service.Writes==1 && service.Files.Count==1 && service.Files.ContainsKey(path) &&
            journal.Drafts.Single().Date==other && !journal.Get(date).Pending,"Only selected day is submitted, exactly one write");
        var first=service.Files[path];
        Check(first.Contains("共 4 条记录") && first.Contains("三道错题。\n明天") && first.Contains("最后一条总结 📝") &&
            w.Editor.Text=="" && first.IndexOf("练了") < first.IndexOf("最后一条"),"Final text, line breaks, emoji and order preserved");
        Check(!System.Text.RegularExpressions.Regex.IsMatch(first,@"\b\d{2}:\d{2}\b") &&
            first.Contains($"# {date:yyyy-MM-dd}") && first.Contains("### 学习"),"Markdown contains date and categories without clock times");
        Check(!w.SubmitButton.IsEnabled && w.Status.Text.Contains("已提交"),"Submitted date clearly marked");
        Submit();
        Check(service.Writes==1,"Unchanged day is not submitted twice");
        var row=(Grid)((Border)w.Rows.Children[0]).Child;
        Check(row.Children[0] is Border && row.Children[1] is TextBox,"Entry row starts with category, then text");
        Click((Button)((StackPanel)row.Children[2]).Children[0]);
        Check(w.Editor.Text.Contains("第二章") && w.SaveText.Text=="保存修改","Editing opens the requested record");
        w.Editor.Text="完成了第三章习题";
        Click(w.SaveButton);
        Check(service.Writes==1 && journal.Get(date).Pending,"Editing a submitted record remains local");
        w.SearchBox.Text="吉他";
        var caption=((TextBlock)((StackPanel)((Button)w.Results.Children[0]).Content).Children[0]).Text;
        Check(w.Results.Children.Count==1 && journal.Search("学习").Count()==1 && caption==$"{date:yyyy-MM-dd}  ·  娱乐","Search caption omits time");
        Click((Button)w.Results.Children[0]);
        Check(w.Rows.Children.Count==4 && w.Overlay.Visibility==Visibility.Collapsed,"Selecting a search result opens the day");
        service.Offline=true;
        Submit();
        Check(w.Status.Text.Contains("已存本机") && new Journal(folder).Get(date).Pending,"Failed submission persists on disk");
        service.Offline=false;
        var previousRequests=service.Requests;
        Idle();
        Check(service.Requests==previousRequests,"No implicit retry after a network failure");
        service.MakePublic=true;
        Submit();
        Check(service.Writes==1 && w.Status.Text.Contains("已存本机"),"Public repo blocked");
        service.MakePublic=false;
        service.OnWrite=()=>journal.Save(date,null,"工作","提交后新写的内容");
        Submit();
        Check(service.Writes==2 && journal.Get(date).Pending && service.Files[path].Contains("第三章") &&
            !service.Files[path].Contains("提交后新写"),"Edits during submission wait for another click");
        service.OnWrite=null;
        Select(date);
        Submit();
        Check(service.Writes==3 && !journal.Get(date).Pending && service.Files[path].Contains("提交后新写"),"Next click submits remaining changes");
        var id=journal.Get(date).Entries[1].Id;
        journal.Save(date,id,"运动","<script> & @test\n[链接](https://example.invalid)");
        Select(date);
        service.DropResponse=true;
        Submit();
        Check(service.Files[path].Contains("&lt;script&gt; &amp;") && journal.Get(date).Pending,"Escape markup and persist in-flight revision");
        service.DropResponse=false;
        var restored=new Journal(folder);
        var uploader=new Uploader(restored,github);
        void Upload(DateOnly d) => uploader.Upload(restored.Get(d),CancellationToken.None).GetAwaiter().GetResult();
        int writes=service.Writes;
        Upload(date);
        Check(service.Writes==writes && !restored.Get(date).Pending,"Manual retry after lost response does not duplicate a commit");
        var saved=service.Files[path];
        service.Files[path]="remote edit";
        restored.Save(date,id,"运动","改为 7 公里");
        try { Upload(date); } catch(SyncProblem) { }
        Check(restored.Get(date).Pending && service.Files[path]=="remote edit","Unrelated remote edits preserved");
        service.Files[path]=saved;
        Upload(date);
        restored.Delete(date,id);
        Check(service.Files[path].Contains("7 公里") && restored.Get(date).Pending,"Deletion alone is local");
        Upload(date);
        Check(!service.Files[path].Contains("7 公里") && service.Files[path].Contains("吉他"),"Deletion takes effect after day submission");
        restored.Delete(other,restored.Get(other).Entries.Single().Id);
        Check(!restored.Get(other).Pending && service.Files.Count==1,"Empty never-submitted draft needs no commit");
        var past=new DateOnly(2024,2,29);
        restored.Save(past,null,"工作","补记");
        Upload(past);
        Check(service.Files.ContainsKey("daily/2024/02/2024-02-29.md"),"Leap-day backfill and path");
        restored.Delete(past,restored.Get(past).Entries.Single().Id);
        Upload(past);
        Check(service.Files.Count==1 && !new Journal(folder).Drafts.Any(),"Confirmed deletion of last record updates only that date");
        Click(w.StatusButton);
        Snapshot(w,Path.Combine(root,"sync.png"));
        w.Close();
        CheckLegacy(root);
        CheckLocal(root);
    }

    static void CheckLegacy(string root)
    {
        var dir=Directory.CreateDirectory(Path.Combine(root,"legacy-"+Guid.NewGuid().ToString("N"))).FullName;
        var date=DateOnly.FromDateTime(DateTime.Today);
        var file=Path.Combine(dir,$"{date:yyyy-MM-dd}.json");
        var id=Guid.NewGuid();
        var oldText=$"# {date:yyyy-MM-dd}\n\n### 22:15 · 日常\n\n<pre>旧版内容</pre>\n";
        var old=new { Date=date,Target="70314/main", Entries=new[]{new {Id=id,Created=DateTimeOffset.Now,Category="日常",Body="旧版内容"}},
            Sha=GitHub.Blob(oldText),Pending=false,Attempt=(string?)null,Uploaded=DateTimeOffset.Now };
        File.WriteAllText(file,JsonSerializer.Serialize(old));
        var store=new Journal(dir);
        var item=store.Get(date);
        var server=new FakeServer();
        server.Files[item.PathOnGitHub]=oldText;
        var window=new MainWindow(store,Linked(server));
        Check(item.Entries.Single().Id==id && item.Sha==old.Sha && item.Pending &&
            item.Entries.Single().Body=="旧版内容" && server.Requests==0,"Legacy migration keeps existing records and SHA without remote changes");
        Check(!File.ReadAllText(file).Contains("Created") && !File.ReadAllText(file).Contains("Uploaded") &&
            File.Exists(file+".bak"),"Time metadata removed from active JSON with backup");
        Click(window.SubmitButton);
        Check(server.Writes==1 && server.Files[item.PathOnGitHub].Contains("旧版内容") &&
            !server.Files[item.PathOnGitHub].Contains("22:15") && !new Journal(dir).Drafts.Any(),
            "One explicit submission replaces old format without timestamps");
        window.Close();
    }

    static void CheckLocal(string root)
    {
        var folder=Directory.CreateDirectory(Path.Combine(root,"local-"+Guid.NewGuid().ToString("N"))).FullName;
        var notes=new Journal(folder);
        var server=new FakeServer();
        var file=Path.Combine(folder,"connection.dat");
        var hub=new GitHub(file,server);
        var w=new MainWindow(notes,hub);
        w.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        Check(!hub.Connected && w.SubmitText.Text=="导出当天","No account required on first start");
        var today=DateOnly.FromDateTime(DateTime.Today);
        Snapshot(w,Path.Combine(root,"local-empty.png"));
        void AddLocal(string body, int index)
        {
            w.Editor.Text=body;
            Click((Button)w.Categories.Children[index]);
            Click(w.SaveButton);
        }
        for (int i=1;i<today.Day;i++)
            if (i%3==0 || i%5==0) notes.Save(new DateOnly(today.Year,today.Month,i),null,"日常","记下一个晴朗的午后。");
        AddLocal("晨跑 4 公里。河边新开了一家小店，周末想去尝尝。",3);
        AddLocal("读完《瓦尔登湖》的第一章。明天整理摘录，把喜欢的句子抄进手帐。",1);
        AddLocal("把阳台上的薄荷移到了窗边，给新长出来的小叶子拍了张照片。",0);
        AddLocal("看了一场露天电影，散场时刚好赶上末班车。",4);
        Check(w.Status.Text=="已保存到本机" && server.Requests==0 && w.Rows.Children.Count==4,
            "Local mode never contacts GitHub or prompts for setup");
        Snapshot(w,Path.Combine(root,"daybook.png"));
        Click(w.SettingsButton);
        Snapshot(w,Path.Combine(root,"settings.png"));
        var md=Path.Combine(root,"example.md");
        Export.Save(md,[notes.Get(today)],false);
        Check(File.ReadAllText(md).Contains("薄荷") && !File.ReadAllText(md).Contains("Token"),"UTF-8 Markdown export");
        var zip=Path.Combine(root,"export.zip");
        Export.Save(zip,notes.Days,true);
        using (var archive=System.IO.Compression.ZipFile.OpenRead(zip))
            Check(archive.Entries.Count==notes.Days.Count() &&
                archive.Entries.All(x=>x.FullName.StartsWith("daily/")&&x.FullName.EndsWith(".md")),
                "ZIP contains only dated Markdown files");
        Check(!GitHub.ValidName("test/..") && !GitHub.ValidName("test/abc?ref=other") &&
              !GitHub.ValidName("https://other.test/a") && GitHub.ValidName("example/notebook"),"Repository validation");
        w.RepoInput.Text="example/notebook";
        w.TokenInput.Password="fake";
        w.Remember.IsChecked=true;
        Click(w.ConnectButton);
        Check(hub.Connected && server.Writes==0 && w.SubmitText.Text=="提交当天","Connecting does not upload notes");
        Check(File.Exists(file) && !Encoding.UTF8.GetString(File.ReadAllBytes(file)).Contains("fake"),"Remembered profile protected by Windows");
        using(var restored=new GitHub(file,new FakeServer()))
            Check(restored.Target==hub.Target,"Restore protected settings");
        Click(w.BackButton);
        Click(w.SubmitButton);
        Check(server.Writes==1 && !notes.Get(today).Pending,"First manual backup to configured account");
        Check(notes.Get(today).ForTarget("different/main").Pending &&
            notes.Get(today).ForTarget("different/main").Sha==null,"Repository change cannot reuse old revision");
        server.RepositoryId++;
        AddLocal("后来又看见一只小猫。",0);
        Click(w.SubmitButton);
        Check(server.Writes==1 && notes.Get(today).Pending,"Replaced repository cannot receive notes");
        Click(w.SettingsButton);
        Click(w.DisconnectButton);
        Check(!hub.Connected && !File.Exists(file) && notes.Get(today).Entries.Count==5,"Disconnect forgets profile and keeps entries");
        Click(w.BackButton);
        w.Close();
    }
}

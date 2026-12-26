using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

sealed class BankHost:IDisposable
{
 readonly string root; readonly HttpListener listener=new HttpListener(); readonly int port;
 readonly Func<BankStateSnapshot> readState; readonly Func<BankAnswerRequest,string,string,BankAnswerResponse> recordAnswer; readonly Func<string,BankFavoriteResponse> toggleFavorite; readonly Dictionary<string,BankQuestionIndex> questionIndex=new Dictionary<string,BankQuestionIndex>(StringComparer.Ordinal);
 public Uri Home { get { return new Uri("http://127.0.0.1:"+port+"/"); } }
 public BankHost(string folder, Func<BankStateSnapshot> read, Func<BankAnswerRequest,string,string,BankAnswerResponse> record, Func<string,BankFavoriteResponse> favorite)
 {
  root=Path.GetFullPath(folder); if(!Directory.Exists(root))throw new DirectoryNotFoundException("知识库目录不存在："+root);
  if(read==null)throw new ArgumentNullException("read"); if(record==null)throw new ArgumentNullException("record"); if(favorite==null)throw new ArgumentNullException("favorite"); readState=read;recordAnswer=record;toggleFavorite=favorite;
  LoadIndex();
  port=58461; var probe=new TcpListener(IPAddress.Loopback,port); probe.Start(); probe.Stop();
  listener.Prefixes.Add("http://127.0.0.1:"+port+"/"); listener.Start(); Task.Run((Action)Accept);
 }
 void LoadIndex()
 {
  string path=Path.Combine(root,"bank-data.js"),prefix="window.YUNNAN_BANK=";
  if(!File.Exists(path))throw new FileNotFoundException("知识库缺少构建后的离线题目数据。",path);
  string text=File.ReadAllText(path,Encoding.UTF8);if(text.Length>24*1024*1024||!text.StartsWith(prefix,StringComparison.Ordinal))throw new InvalidDataException("离线题库bundle格式错误。");
  string json=text.Substring(prefix.Length).Trim();if(json.EndsWith(";",StringComparison.Ordinal))json=json.Substring(0,json.Length-1);
  using(var stream=new MemoryStream(Encoding.UTF8.GetBytes(json))){var data=(BankRuntimeIndex)new DataContractJsonSerializer(typeof(BankRuntimeIndex)).ReadObject(stream);if(data==null||data.questions==null||data.questions.Count<800||data.questions.Count>30000)throw new InvalidDataException("离线题库数量未通过校验。");foreach(var q in data.questions){if(q==null||string.IsNullOrWhiteSpace(q.id)||q.id.Length>128||!BankProgress.ValidLetters(q.answer)||questionIndex.ContainsKey(q.id))throw new InvalidDataException("离线题库存在重复题号或无效答案。");questionIndex.Add(q.id,q);}}
 }
 async void Accept()
 {
  while(listener.IsListening)
  {
   HttpListenerContext ctx=null;try{ctx=await listener.GetContextAsync();}catch{break;}
   Task.Run(()=>Reply(ctx));
  }
 }
 void Reply(HttpListenerContext ctx)
 {
  try
  {
   string rel=Uri.UnescapeDataString(ctx.Request.Url.AbsolutePath.TrimStart('/'));if(string.IsNullOrEmpty(rel))rel="index.html";
   if(rel.StartsWith("api/",StringComparison.Ordinal)) { Api(ctx,rel);return; }
   string full=Path.GetFullPath(Path.Combine(root,rel.Replace('/',Path.DirectorySeparatorChar)));string prefix=root.TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
   if(!full.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)){ctx.Response.StatusCode=403;ctx.Response.Close();return;}
   if(!File.Exists(full)){ctx.Response.StatusCode=404;ctx.Response.Close();return;}
   var info=new FileInfo(full);if(info.Length>24*1024*1024){ctx.Response.StatusCode=413;ctx.Response.Close();return;}
   string ext=Path.GetExtension(full).ToLowerInvariant();ctx.Response.ContentType=ext==".html"?"text/html; charset=utf-8":ext==".js"?"application/javascript; charset=utf-8":ext==".css"?"text/css; charset=utf-8":ext==".json"?"application/json; charset=utf-8":ext==".png"?"image/png":ext==".jpg"||ext==".jpeg"?"image/jpeg":ext==".webp"?"image/webp":ext==".svg"?"image/svg+xml":"application/octet-stream";ctx.Response.ContentLength64=info.Length;ctx.Response.Headers["Cache-Control"]="no-store";
   using(var input=File.OpenRead(full)){input.CopyTo(ctx.Response.OutputStream);}ctx.Response.Close();
  }
  catch{try{ctx.Response.StatusCode=500;ctx.Response.Close();}catch{}}
 }
 void Api(HttpListenerContext ctx,string path)
 {
  string origin=ctx.Request.Headers["Origin"],expected=ctx.Request.Url.GetLeftPart(UriPartial.Authority);
  if(!string.IsNullOrEmpty(origin)&&!string.Equals(origin,expected,StringComparison.OrdinalIgnoreCase)){ctx.Response.StatusCode=403;ctx.Response.Close();return;}
  if(path=="api/bank-state"&&ctx.Request.HttpMethod=="GET"){WriteJson(ctx,readState());return;}
  if(ctx.Request.HttpMethod!="POST"){ctx.Response.StatusCode=405;ctx.Response.Close();return;}
  if(ctx.Request.ContentLength64>8192){ctx.Response.StatusCode=413;ctx.Response.Close();return;}
  using(var buffer=new MemoryStream()){byte[] bytes=new byte[4096];int count;while((count=ctx.Request.InputStream.Read(bytes,0,bytes.Length))>0){if(buffer.Length+count>8192){ctx.Response.StatusCode=413;ctx.Response.Close();return;}buffer.Write(bytes,0,count);}buffer.Position=0;
   if(path=="api/bank-answer"){var request=(BankAnswerRequest)new DataContractJsonSerializer(typeof(BankAnswerRequest)).ReadObject(buffer);BankQuestionIndex question;if(request==null||string.IsNullOrWhiteSpace(request.questionId)||!questionIndex.TryGetValue(request.questionId,out question)){ctx.Response.StatusCode=404;WriteJson(ctx,new BankAnswerResponse{ok=false,message="真题题号未找到。"});return;}BankProgress.ValidLetters(request.chosen);string time=DateTime.Now.ToString("o",CultureInfo.InvariantCulture);WriteJson(ctx,recordAnswer(new BankAnswerRequest{questionId=question.id,chosen=request.chosen,answeredAt=time},question.answer,question.subject));return;}
   if(path=="api/bank-favorite"){var request=(BankFavoriteRequest)new DataContractJsonSerializer(typeof(BankFavoriteRequest)).ReadObject(buffer);if(request==null||!questionIndex.ContainsKey(request.questionId)){ctx.Response.StatusCode=404;WriteJson(ctx,new BankFavoriteResponse{ok=false,message="真题题号未找到。"});return;}WriteJson(ctx,toggleFavorite(request.questionId));return;}
   ctx.Response.StatusCode=404;ctx.Response.Close();
  }
 }
 static void WriteJson(HttpListenerContext ctx,object data)
 {
  using(var buffer=new MemoryStream()){new DataContractJsonSerializer(data.GetType()).WriteObject(buffer,data);byte[] bytes=buffer.ToArray();ctx.Response.StatusCode=200;ctx.Response.ContentType="application/json; charset=utf-8";ctx.Response.Headers["Cache-Control"]="no-store";ctx.Response.ContentLength64=bytes.Length;ctx.Response.OutputStream.Write(bytes,0,bytes.Length);ctx.Response.Close();}
 }
 public void Dispose(){try{listener.Stop();listener.Close();}catch{}}
}

public sealed class TaskView
{
    public int SubjectIndex { get; set; }
    public string Subject { get; set; }
    public string Goal { get; set; }
    public bool Done { get; set; }
    public bool Active { get; set; }
    public string Badge { get; set; }
}
public sealed class DayView
{
    public int Index { get; set; }
    public string Number { get; set; }
    public string Phase { get; set; }
    public string Dates { get; set; }
    public string Badge { get; set; }
}
public sealed class MistakeView
{
    public int Id { get; set; }
    public string Point { get; set; }
    public string Why { get; set; }
    public string Status { get; set; }
    public string StatusColor { get; set; }
    public string Meta { get; set; }
}
sealed class WeekChoice
{
    public DateTime Start { get; set; }
    public string Label { get { return Start.ToString("MM.dd") + " — " + Start.AddDays(6).ToString("MM.dd") + " · 日历周"; } }
}
sealed class StudyWindow
{
    public readonly Window Window;
    public readonly DataStore Store;
    BankHost bankHost;
    public AppState State { get; private set; }
    readonly bool testMode;
    readonly FocusClock clock = new FocusClock();
    readonly DispatcherTimer saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
    readonly DispatcherTimer tickTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
    readonly string[] navNames = { "NavToday", "NavPlan", "NavFocus", "NavMistakes", "NavReview", "NavSettings" };
    readonly string[] pageNames = { "TodayPage", "PlanPage", "FocusPage", "MistakesPage", "ReviewPage", "SettingsPage" };
    readonly string[] pageTitles = { "今日概览", "备考安排", "专注空间", "错题复习", "统计与复盘", "设置" };
    DateTime selectedDate = DateTime.Today, noteDate = DateTime.Today, calendarDate = DateTime.Today;
    bool loading, dirty;
    string reviewKey;
    int selectedMistake;

    public StudyWindow(DataStore dataStore, bool testing)
    {
        Store = dataStore; State = Store.Load(); testMode = testing;
        using (var ui = Assembly.GetExecutingAssembly().GetManifestResourceStream("UI.xaml"))
        { if (ui == null) throw new InvalidDataException("缺少内嵌界面资源。"); Window = (Window)XamlReader.Load(ui); }
        var area = SystemParameters.WorkArea;
        Window.Width = Math.Min(Window.Width, area.Width - 24); Window.Height = Math.Min(Window.Height, area.Height - 24);
        if (testing) Window.Title += " · 隔离验收数据";
        for (int i = 0; i < navNames.Length; i++)
        { int index = i; C<RadioButton>(navNames[i]).Checked += (s, e) => Safe(() => ShowPage(index)); }
        Button("MinimizeButton", () => Window.WindowState = WindowState.Minimized);
        Button("MaximizeButton", () => Window.WindowState = Window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized);
        Button("CloseButton", () => Window.Close());
        Window.Closing += (s, e) => { try { Flush(); saveTimer.Stop(); tickTimer.Stop(); } catch (Exception error) { e.Cancel = true; ShowError(error); } };
        Window.Closed += (s, e) => { SystemEvents.PowerModeChanged -= OnPowerMode; if (bankHost != null) bankHost.Dispose(); };
        SystemEvents.PowerModeChanged += OnPowerMode;
        saveTimer.Tick += (s, e) => { saveTimer.Stop(); Safe(() => Flush()); };
        tickTimer.Tick += (s, e) => Safe(Tick);
        WireToday(); WirePlan(); WireFocus(); WireMistakes(); WireReview(); WireSettings(); WireScores(); WireKnowledgeBank();
        RefreshSettings(); RebuildSchedule(); RefreshAll();
        Status(Store.RecoveryNotice ?? "云南省考独立版 · 所有修改自动保存");
        tickTimer.Start();
    }
    public T C<T>(string name) where T : class
    { var control = Window.FindName(name) as T; if (control == null) throw new InvalidDataException("界面缺少控件：" + name); return control; }
    void Button(string name, Action action) { C<Button>(name).Click += (s, e) => Safe(action); }
    void Safe(Action action) { try { action(); } catch (Exception error) { if (testMode) throw; ShowError(error); } }
    void ShowError(Exception error) { Status("未保存成功，请检查：" + error.Message); MessageBox.Show(Window, error.Message, "省考助手", MessageBoxButton.OK, MessageBoxImage.Error); }
    void Status(string text) { C<TextBlock>("AppStatus").Text = text; }
    public void ShowPage(int index)
    {
        for (int i = 0; i < pageNames.Length; i++) C<FrameworkElement>(pageNames[i]).Visibility = i == index ? Visibility.Visible : Visibility.Collapsed;
        C<TextBlock>("Breadcrumb").Text = "云南省考 / " + pageTitles[index];
        if (index == 3) RefreshMistakes();
        if (index == 4) RefreshStats();
    }
    public void Flush()
    {
        saveTimer.Stop();
        if (!dirty) { Status("尚无学习记录更改 · 浏览不会创建档案"); return; }
        Store.Save(State); dirty = false;
        C<TextBlock>("NoteStatus").Text = selectedDate <= DateTime.Today ? "已自动保存" : "未来日期 · 仅预览";
        C<TextBlock>("ReviewSaved").Text = "自动保存 " + DateTime.Now.ToString("HH:mm:ss");
        Status("已保存到本机 · " + DateTime.Now.ToString("HH:mm:ss"));
    }
    void SaveNow() { dirty = true; Flush(); }
    void QueueSave() { dirty = true; saveTimer.Stop(); saveTimer.Start(); }
    void WireToday()
    {
        Button("TodayDateButton", () =>
        {
            if (selectedDate != DateTime.Today) { SelectDate(DateTime.Today); return; }
            var picker = C<DatePicker>("HistoryDate");
            loading = true; picker.SelectedDate = selectedDate; loading = false;
            picker.Visibility = picker.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        });
        C<DatePicker>("HistoryDate").SelectedDateChanged += (s, e) => { if (!loading && C<DatePicker>("HistoryDate").SelectedDate.HasValue) Safe(() => SelectDate(C<DatePicker>("HistoryDate").SelectedDate.Value)); };
        C<ItemsControl>("TasksList").AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((s, e) =>
        {
            var check = e.OriginalSource as CheckBox ?? e.Source as CheckBox; if (check == null || loading || selectedDate > DateTime.Today) return;
            var task = check.DataContext as TaskView; if (task == null) return;
            Safe(() => { Plan.Day(State, selectedDate, true).Tasks[task.SubjectIndex] = check.IsChecked == true; SaveNow(); RefreshAll(); });
        }));
        C<TextBox>("DailyNote").TextChanged += (s, e) =>
        { if (loading || noteDate > DateTime.Today) return; Plan.Day(State, noteDate, true).Note = C<TextBox>("DailyNote").Text; C<TextBlock>("NoteStatus").Text = "保存中…"; QueueSave(); };
        Button("MiniStart", () => { C<RadioButton>("NavFocus").IsChecked = true; if (!clock.Running) clock.Start(); RenderClock(); });
        Button("TodayGuide", ShowBeginnerGuide);
    }
    public void SelectDate(DateTime date) { selectedDate = date.Date; C<DatePicker>("HistoryDate").Visibility = Visibility.Collapsed; RefreshToday(); }
    void RefreshToday()
    {
        var day = Plan.Day(State, selectedDate, false);
        int index = Plan.Index(State, selectedDate); var training = Plan.Schedule(State)[index];
        C<TextBlock>("TodayEyebrow").Text = selectedDate.ToString("M月d日，dddd", CultureInfo.GetCultureInfo("zh-CN"));
        string caption = selectedDate < Plan.Start(State) ? "学习尚未开始 · 以下预览第1天基础内容" : selectedDate > Plan.End(State) ? "计划时段已结束 · 不等于已经学完，可调整起点继续" : "第" + (index + 1) + "/" + Plan.Count(State) + "天 · " + Plan.Phases[training.Phase] + " · " + training.Title;
        if (Plan.Count(State) < 70) caption += " · 截止日前仅显示按序基础内容，完整路线覆盖不足";
        C<TextBlock>("TasksCaption").Text = caption;
        C<Button>("TodayDateButton").Content = selectedDate == DateTime.Today ? "切换日期" : "回到今天";
        loading = true;
        C<ItemsControl>("TasksList").ItemsSource = Enumerable.Range(0, 4).Select(i => new TaskView { SubjectIndex = i, Subject = Plan.Subjects[i], Goal = Plan.Goal(training, i, State.PaperType), Active = selectedDate <= DateTime.Today, Done = day != null && day.Tasks[i], Badge = day != null && day.Tasks[i] ? "已完成" : "待完成" }).ToArray();
        noteDate = selectedDate; C<TextBox>("DailyNote").Text = day == null ? "" : day.Note ?? ""; C<TextBox>("DailyNote").IsReadOnly = selectedDate > DateTime.Today;
        loading = false;
        C<TextBlock>("NoteStatus").Text = selectedDate <= DateTime.Today ? "自动保存" : "未来日期 · 仅预览";
        C<TextBlock>("MetricDone").Text = Plan.Done(day) + " / 4";
        C<TextBlock>("MetricFocus").Text = (day == null ? 0 : day.FocusMin).ToString();
        C<TextBlock>("MetricStreak").Text = Plan.Streak(State, DateTime.Today).ToString();
        C<TextBlock>("MetricDue").Text = State.Mistakes.Count(m => !m.Completed && string.CompareOrdinal(m.Redo, Plan.Key(DateTime.Today)) <= 0).ToString();
        RenderHeader(); RefreshChart();
    }
    void RenderHeader()
    {
        if (string.IsNullOrWhiteSpace(State.ExamDate)) { C<TextBlock>("ExamDays").Text = "3月左右"; C<TextBlock>("ExamDays").FontSize = 24; C<TextBlock>("ExamUnit").Text = ""; C<TextBlock>("ExamHint").Text = "从零起步 · 具体考日待公告"; }
        else { int days = (Plan.Date(State.ExamDate) - DateTime.Today).Days; C<TextBlock>("ExamDays").Text = Math.Abs(days).ToString(); C<TextBlock>("ExamDays").FontSize = 31; C<TextBlock>("ExamUnit").Text = "天"; C<TextBlock>("ExamHint").Text = days >= 0 ? "距自设笔试日 " + State.ExamDate : "自设考试日期已过"; }
        int index = Plan.Index(State, DateTime.Today);
        C<TextBlock>("SidebarPhase").Text = DateTime.Today < Plan.Start(State) ? "尚未开始 · 先认识考试" : DateTime.Today > Plan.End(State) ? "计划时段结束 · 不代表掌握" : Plan.Phases[Plan.Schedule(State)[index].Phase] + " · 第" + (index + 1) + "天";
        int completed = Enumerable.Range(0, Plan.Count(State)).Sum(i => Plan.Done(Plan.Day(State, Plan.Start(State).AddDays(i), false)));
        C<ProgressBar>("YearProgress").Value = 100.0 * completed / (Plan.Count(State) * Plan.Subjects.Length);
    }
    void RefreshChart()
    {
        int max = Math.Max(60, Enumerable.Range(0, 7).Select(i => Plan.Day(State, DateTime.Today.AddDays(-i), false)).Where(d => d != null).Select(d => d.FocusMin).DefaultIfEmpty(0).Max());
        C<ItemsControl>("MiniChart").ItemsSource = Enumerable.Range(0, 7).Select(i => { DateTime date = DateTime.Today.AddDays(i - 6); var d = Plan.Day(State, date, false); int value = d == null ? 0 : d.FocusMin; return new { Day = date.ToString("MM.dd"), ValueLabel = value == 0 ? "" : value + "m", Height = value == 0 ? 3.0 : Math.Max(5, value * 38.0 / max), Fill = value > 0 ? "#668354" : "#DCE3D6" }; }).ToArray();
        C<TextBlock>("WeekFocusLabel").Text = "专注 " + Plan.Focus(State, DateTime.Today.AddDays(-6), DateTime.Today) + " 分钟 · 仅真实记录";
    }
    void WirePlan()
    {
        C<ComboBox>("PhaseFilter").SelectedIndex = 0;
        C<ComboBox>("PhaseFilter").SelectionChanged += (s, e) => { if (!loading) RefreshPlan(); };
        C<ListBox>("WeekList").SelectionChanged += (s, e) => { var row = C<ListBox>("WeekList").SelectedItem as DayView; if (row != null) ShowPlanDetail(row.Index); };
        Button("CurrentWeekButton", () => { C<ComboBox>("PhaseFilter").SelectedIndex = 0; RefreshPlan(); var list = C<ListBox>("WeekList"); list.SelectedIndex = Plan.Index(State, DateTime.Today); list.ScrollIntoView(list.SelectedItem); });
        Button("OpenPapers", () => OpenPath(@"E:\省考\云南省考真题_2022-2026"));
        Button("BeginnerGuide", ShowBeginnerGuide);
    }
    void RefreshPlan()
    {
        int filter = C<ComboBox>("PhaseFilter").SelectedIndex;
        var rows = Plan.Schedule(State).Where(d => filter <= 0 || d.Phase == filter - 1).Select(d => new DayView { Index = d.Index, Number = (d.Index + 1).ToString("00"), Phase = d.Title, Dates = Plan.Start(State).AddDays(d.Index).ToString("MM.dd") + " · " + Plan.Phases[d.Phase], Badge = Plan.Start(State).AddDays(d.Index) == DateTime.Today ? "今天" : "查看" }).ToList();
        var list = C<ListBox>("WeekList"); list.ItemsSource = rows; list.SelectedItem = rows.FirstOrDefault(r => r.Index == Plan.Index(State, DateTime.Today)) ?? rows.FirstOrDefault();
    }
    void ShowPlanDetail(int index)
    {
        var day = Plan.Schedule(State)[index]; C<TextBlock>("PlanWeekTitle").Text = "DAY " + (index + 1).ToString("00") + " · " + day.Title;
        C<TextBlock>("PlanWeekDates").Text = Plan.Key(Plan.Start(State).AddDays(index)) + " · " + Plan.Phases[day.Phase];
        C<ItemsControl>("PlanWeekGoals").ItemsSource = Enumerable.Range(0, 4).Select(i => new { Subject = Plan.Subjects[i], Goal = Plan.Goal(day, i, State.PaperType) }).ToArray();
        C<Button>("OpenPapers").Visibility = day.Phase >= 3 ? Visibility.Visible : Visibility.Collapsed;
    }
    void WireFocus()
    {
        foreach (int value in new[] { 25, 45, 60, 90 }) { int minutes = value; Button("Preset" + value, () => ChangePreset(minutes)); }
        Button("XingceTimer", () => ChangePreset(120)); Button("ShenlunTimer", () => ChangePreset(150));
        Button("FocusStart", () => { if (clock.Running) clock.Pause(); else clock.Start(); RenderClock(); });
        Button("FocusReset", () => { clock.Reset(clock.Minutes); RenderClock(); });
    }
    void ChangePreset(int minutes)
    {
        if (clock.Running && !testMode && MessageBox.Show(Window, "切换时长会重置当前这一轮，继续吗？", "切换专注时长", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        clock.Reset(minutes); RenderClock();
    }
    void OnPowerMode(object sender, PowerModeChangedEventArgs e)
    { if (e.Mode == PowerModes.Suspend) Window.Dispatcher.BeginInvoke(new Action(() => { clock.Pause(); RenderClock(); Status("电脑休眠，专注已暂停；恢复后手动继续。"); })); }
    void Tick()
    {
        if (clock.Tick()) { Plan.Day(State, DateTime.Today, true).FocusMin += clock.Minutes; SaveNow(); RefreshAll(); Status("完成一轮 " + clock.Minutes + " 分钟，已计入今日。休息一下。"); }
        if (calendarDate != DateTime.Today) { if (selectedDate == calendarDate) SelectDate(DateTime.Today); calendarDate = DateTime.Today; RefreshAll(); }
        RenderClock();
    }
    void RenderClock()
    {
        C<TextBlock>("FocusTimer").Text = clock.Display; C<TextBlock>("MiniTimer").Text = clock.Display;
        bool partial = clock.Remaining > 0 && clock.Remaining < clock.Minutes * 60;
        C<TextBlock>("FocusStatus").Text = clock.Running ? "正在专注" : partial ? "已暂停" : clock.Remaining <= 0 ? "本轮已完成" : "准备开始";
        C<Button>("FocusStart").Content = clock.Running ? "暂停" : partial ? "继续专注" : "开始专注";
        C<Button>("MiniStart").Content = clock.Running ? "查看专注 →" : partial ? "继续专注 →" : "开始专注 →";
        C<TextBlock>("MiniTimerHint").Text = "本轮 " + clock.Minutes + " 分钟 · 完成后自动记录";
        var today = Plan.Day(State, DateTime.Today, false); C<TextBlock>("FocusTotal").Text = "今天已经专注 " + (today == null ? 0 : today.FocusMin) + " 分钟";
        double p = clock.Progress, angle = Math.Max(.00001, p * 359.9) * Math.PI / 180;
        var figure = new PathFigure { StartPoint = new Point(121, 8) };
        figure.Segments.Add(new ArcSegment(new Point(121 + 113 * Math.Sin(angle), 121 - 113 * Math.Cos(angle)), new Size(113, 113), 0, p > .5, SweepDirection.Clockwise, true));
        C<System.Windows.Shapes.Path>("TimerArc").Data = new PathGeometry(new[] { figure });
    }
    void WireMistakes()
    {
        Button("AddMistake", AddMistakeDialog); Button("Redo3", () => ScheduleMistake(3)); Button("Redo14", () => ScheduleMistake(14));
        Button("MasterMistake", () => { var m = SelectedMistake(); if (m != null) { m.Completed = true; m.ReviewCount++; SaveNow(); RefreshAll(); } });
        Button("DeleteMistake", () => { var m = SelectedMistake(); if (m != null && Confirm("删除「" + m.Point + "」？")) { State.Mistakes.Remove(m); selectedMistake = 0; SaveNow(); RefreshAll(); } });
        C<ComboBox>("MistakeFilter").SelectedIndex = 0;
        C<ComboBox>("MistakeFilter").SelectionChanged += (s, e) => RefreshMistakes(); C<TextBox>("MistakeSearch").TextChanged += (s, e) => RefreshMistakes();
        C<ListBox>("MistakeList").SelectionChanged += (s, e) => { var row = C<ListBox>("MistakeList").SelectedItem as MistakeView; selectedMistake = row == null ? 0 : row.Id; EnableMistakeActions(); };
    }
    bool Confirm(string text) { return testMode || MessageBox.Show(Window, text, "云南省考助手", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes; }
    Mistake SelectedMistake() { return State.Mistakes.FirstOrDefault(m => m.Id == selectedMistake); }
    void EnableMistakeActions() { foreach (string name in new[] { "Redo3", "Redo14", "MasterMistake", "DeleteMistake" }) C<Button>(name).IsEnabled = selectedMistake != 0; }
    void ScheduleMistake(int days) { var m = SelectedMistake(); if (m == null) return; m.Redo = Plan.Key(DateTime.Today.AddDays(days)); m.Completed = false; SaveNow(); RefreshAll(); }
    void RefreshMistakes()
    {
        int selected = selectedMistake, filter = C<ComboBox>("MistakeFilter").SelectedIndex; string query = C<TextBox>("MistakeSearch").Text.Trim();
        var rows = State.Mistakes.Where(m => (filter != 0 || !m.Completed) && (filter != 1 || (!m.Completed && string.CompareOrdinal(m.Redo, Plan.Key(DateTime.Today)) <= 0)) && (filter != 2 || m.Completed) && ((m.Subject + " " + m.Point + " " + m.Why).IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0))
            .OrderBy(m => m.Completed).ThenBy(m => m.Redo).Select(m => new MistakeView { Id = m.Id, Point = m.Point, Why = m.Why ?? "", Status = m.Completed ? "已掌握" : string.CompareOrdinal(m.Redo, Plan.Key(DateTime.Today)) <= 0 ? "已到期" : "待复测", StatusColor = m.Completed ? "#326A53" : string.CompareOrdinal(m.Redo, Plan.Key(DateTime.Today)) <= 0 ? "#9C5337" : "#6D7D63", Meta = m.Subject + " · 复测 " + m.Redo + " · 掌握标记 " + m.ReviewCount + "次" }).ToList();
        var list = C<ListBox>("MistakeList"); list.ItemsSource = rows; list.SelectedItem = rows.FirstOrDefault(m => m.Id == selected);
        C<Border>("MistakeEmpty").Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed; EnableMistakeActions();
    }
    void AddMistakeDialog()
    {
        var dialog = new Window { Owner = Window, Title = "记录一道省考错题", Width = 540, Height = 590, MinWidth = 480, MinHeight = 500, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Brushes.White, FontFamily = Window.FontFamily, FontSize = 13 };
        dialog.Resources.MergedDictionaries.Add(Window.Resources);
        var root = new StackPanel { Margin = new Thickness(24) };
        root.Children.Add(new TextBlock { Text = "留下错因，约好下一次重做。", FontSize = 20, Margin = new Thickness(0, 0, 0, 20) });
        var subject = new ComboBox { ItemsSource = Plan.MistakeSubjects, SelectedIndex = 0 }; root.Children.Add(new TextBlock { Text = "科目 / 模块" }); root.Children.Add(subject);
        var point = new TextBox { MaxLength = 5000, Margin = new Thickness(0, 7, 0, 15) }; root.Children.Add(new TextBlock { Text = "题源题号 / 考点", Margin = new Thickness(0, 15, 0, 0) }); root.Children.Add(point);
        var reason = new TextBox { Height = 115, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxLength = 200000, Margin = new Thickness(0, 7, 0, 15) }; root.Children.Add(new TextBlock { Text = "错因 / 正确思路" }); root.Children.Add(reason);
        var redo = new DatePicker { SelectedDate = DateTime.Today.AddDays(3), Margin = new Thickness(0, 7, 0, 20) }; root.Children.Add(new TextBlock { Text = "下次复测" }); root.Children.Add(redo);
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = "取消", IsCancel = true, Margin = new Thickness(0, 0, 10, 0) }; row.Children.Add(cancel);
        var save = new Button { Content = "保存错题", Style = (Style)Window.Resources["Primary"] }; row.Children.Add(save); root.Children.Add(row);
        save.Click += (s, e) => { if (string.IsNullOrWhiteSpace(point.Text) || !redo.SelectedDate.HasValue) { MessageBox.Show(dialog, "请填写考点和有效复测日期。"); return; } dialog.DialogResult = true; };
        dialog.Content = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        if (dialog.ShowDialog() != true) return;
        State.Mistakes.Add(new Mistake { Id = State.Mistakes.Select(m => m.Id).DefaultIfEmpty(0).Max() + 1, Subject = (string)subject.SelectedItem, Point = point.Text.Trim(), Why = reason.Text.Trim(), Redo = Plan.Key(redo.SelectedDate.Value) }); SaveNow(); RefreshAll();
    }
    void WireReview()
    {
        C<ComboBox>("ReviewWeek").DisplayMemberPath = "Label";
        C<ComboBox>("ReviewWeek").SelectionChanged += (s, e) => { if (!loading) LoadReview(); };
        C<TextBox>("ReviewEditor").TextChanged += (s, e) =>
        { if (loading || reviewKey == null) return; var review = State.Reviews.FirstOrDefault(r => r.Week == reviewKey); if (review == null) { review = new Review { Week = reviewKey }; State.Reviews.Add(review); } review.Text = C<TextBox>("ReviewEditor").Text; C<TextBlock>("ReviewSaved").Text = "保存中…"; QueueSave(); };
        Button("ReviewSave", Flush);
        Button("ReviewTemplate", () => { var week = C<ComboBox>("ReviewWeek").SelectedItem as WeekChoice; if (week != null && (string.IsNullOrEmpty(C<TextBox>("ReviewEditor").Text) || Confirm("以本周统计模板替换编辑区？原内容会保留在上一份数据备份中。"))) { Flush(); C<TextBox>("ReviewEditor").Text = Plan.ReviewText(State, week.Start); Flush(); } });
    }
    void RebuildSchedule()
    {
        var weeks = new List<WeekChoice>(); for (DateTime d = Plan.Monday(Plan.Start(State)); d <= Plan.End(State); d = d.AddDays(7)) weeks.Add(new WeekChoice { Start = d });
        DateTime todayMonday = Plan.Monday(DateTime.Today); if (!weeks.Any(w => w.Start == todayMonday)) weeks.Add(new WeekChoice { Start = todayMonday }); weeks = weeks.OrderBy(w => w.Start).ToList();
        loading = true; C<ComboBox>("ReviewWeek").ItemsSource = weeks; C<ComboBox>("ReviewWeek").SelectedItem = weeks.FirstOrDefault(w => w.Start == todayMonday) ?? weeks[0]; loading = false;
        LoadReview(); RefreshPlan();
    }
    void LoadReview()
    {
        var week = C<ComboBox>("ReviewWeek").SelectedItem as WeekChoice; if (week == null) return; reviewKey = Plan.Key(week.Start);
        var review = State.Reviews.FirstOrDefault(r => r.Week == reviewKey); loading = true; C<TextBox>("ReviewEditor").Text = review == null ? "" : review.Text; loading = false; C<TextBlock>("ReviewSaved").Text = "自动保存";
    }
    void WireScores()
    {
        C<DatePicker>("ScoreDate").SelectedDate = DateTime.Today; C<TextBox>("ScoreMinutes").Text = "120";
        C<ComboBox>("ScoreSubject").SelectionChanged += (s, e) => C<TextBox>("ScoreMinutes").Text = C<ComboBox>("ScoreSubject").SelectedIndex == 0 ? "120" : "150";
        Button("AddScore", () =>
        {
            double score; int minutes; DateTime? date = C<DatePicker>("ScoreDate").SelectedDate;
            if (!double.TryParse(C<TextBox>("ScoreValue").Text, NumberStyles.Float, CultureInfo.InvariantCulture, out score) || double.IsNaN(score) || double.IsInfinity(score) || score < 0 || score > 100 || !int.TryParse(C<TextBox>("ScoreMinutes").Text, out minutes) || minutes < 1 || minutes > 600 || !date.HasValue) throw new InvalidDataException("得分填0—100；用时填1—600的整数分钟；日期应有效。");
            State.Scores.Add(new MockScore { Id = State.Scores.Select(s => s.Id).DefaultIfEmpty(0).Max() + 1, Date = Plan.Key(date.Value), Subject = C<ComboBox>("ScoreSubject").SelectedIndex == 0 ? "行测" : "申论", Score = score, Minutes = minutes }); SaveNow(); RefreshStats(); C<TextBox>("ScoreValue").Clear();
        });
        Button("DeleteScore", () => { var record = C<ListBox>("ScoreList").SelectedItem as MockScore; if (record != null && Confirm("删除此条模考成绩？")) { State.Scores.Remove(record); SaveNow(); RefreshStats(); } });
    }
    void RefreshStats()
    {
        C<TextBlock>("TotalDays").Text = State.Days.Count(Plan.Learned) + " 天"; C<TextBlock>("TotalFocus").Text = State.Days.Sum(d => d.FocusMin) + " 分钟"; C<TextBlock>("TotalMastered").Text = State.Mistakes.Count(m => m.Completed) + " 题";
        string[] palette = { "#EDF0EA", "#DCE8D4", "#C3D6B7", "#99B586", "#668354" };
        C<ItemsControl>("Heatmap").ItemsSource = Enumerable.Range(0, 14).Select(i => { var date = DateTime.Today.AddDays(i - 13); var day = Plan.Day(State, date, false); int shade = Plan.Learned(day) ? Math.Max(1, Plan.Done(day)) : 0; return new { Number = date.Day.ToString(), Month = date.ToString("MM.dd"), Fill = palette[shade], Ink = shade >= 3 ? "White" : "#465544" }; }).ToArray();
        C<ListBox>("ScoreList").ItemsSource = State.Scores.OrderByDescending(s => s.Date).ThenByDescending(s => s.Id).ToList();
    }
    void WireKnowledgeBank()
    {
        Button("OpenKnowledgeBank", OpenKnowledgeBank);
        C<RadioButton>("NavBank").Click += (s, e) => Safe(OpenKnowledgeBank);
    }
    BankStateSnapshot ReadBankState()
    {
        return Window.Dispatcher.Invoke(new Func<BankStateSnapshot>(() => new BankStateSnapshot { attempts = State.BankAttempts.Select(a => new BankAttempt { QuestionId = a.QuestionId, Chosen = a.Chosen, CorrectAnswer = a.CorrectAnswer, Correct = a.Correct, AnsweredAt = a.AnsweredAt }).ToList(), favorites = State.BankFavorites.ToList() }));
    }
    BankAnswerResponse RecordBankAnswer(BankAnswerRequest request, string answer, string subject)
    {
        return Window.Dispatcher.Invoke(new Func<BankAnswerResponse>(() => { bool correct = BankProgress.Record(State, request.questionId, request.chosen, answer, DateTime.Now.ToString("o", CultureInfo.InvariantCulture), subject); SaveNow(); RefreshAll(); Status(correct ? "题库答对已保存到本机" : "错题已加入原有错题复习并保存到本机"); return new BankAnswerResponse { ok = true, correct = correct, answer = new string(answer.OrderBy(ch => ch).ToArray()), message = correct ? "已保存" : "已保存错题" }; }));
    }
    BankFavoriteResponse ToggleBankFavorite(string questionId)
    {
        return Window.Dispatcher.Invoke(new Func<BankFavoriteResponse>(() => { bool favorite = BankProgress.ToggleFavorite(State, questionId); SaveNow(); RefreshAll(); return new BankFavoriteResponse { ok = true, favorite = favorite, message = favorite ? "已收藏" : "已取消收藏" }; }));
    }
    void OpenKnowledgeBank()
    {
        if (bankHost == null) bankHost = new BankHost(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "knowledge-bank"), ReadBankState, RecordBankAnswer, ToggleBankFavorite);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = bankHost.Home.AbsoluteUri, UseShellExecute = true });
        Status("知识库与题库已在本机浏览器打开；页面端答题与收藏保存在本机浏览器。");
    }
    void WireSettings()
    {
        Button("SaveExamDate", () => { var date = C<DatePicker>("ExamDatePicker").SelectedDate; if (date.HasValue) { Plan.Date(Plan.Key(date.Value)); if (date.Value <= Plan.Start(State) || (date.Value - Plan.Start(State)).Days > 366) throw new InvalidDataException("考试日须晚于学习起点，且相隔不超过366天。"); } Flush(); State.ExamDate = date.HasValue ? Plan.Key(date.Value) : ""; SaveNow(); RebuildSchedule(); RefreshAll(); });
        Button("SavePlanStart", () => { var date = C<DatePicker>("PlanStartPicker").SelectedDate; if (!date.HasValue) throw new InvalidDataException("请选择有效起点日期。"); Plan.Date(Plan.Key(date.Value)); if (!string.IsNullOrWhiteSpace(State.ExamDate) && (date.Value >= Plan.Date(State.ExamDate) || (Plan.Date(State.ExamDate) - date.Value).Days > 366)) throw new InvalidDataException("学习起点须早于考试日，且相隔不超过366天。"); Flush(); State.PlanStart = Plan.Key(date.Value); SaveNow(); RebuildSchedule(); RefreshAll(); });
        C<ComboBox>("PaperTypeCombo").SelectionChanged += (s, e) => { if (!loading && C<ComboBox>("PaperTypeCombo").SelectedIndex >= 0) Safe(() => { State.PaperType = C<ComboBox>("PaperTypeCombo").SelectedIndex; SaveNow(); RefreshToday(); RefreshPlan(); }); };
        C<CheckBox>("KeepOnTop").Click += (s, e) => Safe(() => { State.TopMost = C<CheckBox>("KeepOnTop").IsChecked == true; Window.Topmost = State.TopMost; SaveNow(); });
        Button("OfficialNotice", () => System.Diagnostics.Process.Start("https://ylxf.1237125.cn/TopicWeb/ynskslygwy/index.html"));
        Button("OpenDataFolder", () => { Directory.CreateDirectory(Store.Folder); OpenPath(Store.Folder); });
        Button("ExportData", () => { Flush(); var dialog = new SaveFileDialog { Filter = "云南省考JSON备份|*.json", FileName = "云南省考-备份-" + DateTime.Now.ToString("yyyyMMdd") + ".json" }; if (dialog.ShowDialog(Window) == true) { Store.Export(State, dialog.FileName); Status("已导出省考备份"); } });
        Button("ImportData", () => { var dialog = new OpenFileDialog { Filter = "云南省考JSON备份|*.json" }; if (dialog.ShowDialog(Window) != true) return; var imported = StateJson.Read(dialog.FileName); if (!Confirm("导入会替换省考记录，当前数据会单独备份。继续？")) return; Flush(); Store.Import(imported); State = imported; RefreshSettings(); RebuildSchedule(); RefreshAll(); Status("导入完成；导入前的独立备份已保留。"); });
    }
    void RefreshSettings()
    {
        loading = true; C<DatePicker>("ExamDatePicker").SelectedDate = string.IsNullOrWhiteSpace(State.ExamDate) ? (DateTime?)null : Plan.Date(State.ExamDate); C<DatePicker>("PlanStartPicker").SelectedDate = Plan.Date(State.PlanStart);
        C<ComboBox>("PaperTypeCombo").SelectedIndex = State.PaperType; C<CheckBox>("KeepOnTop").IsChecked = State.TopMost; C<TextBox>("DataPath").Text = Store.FilePath; Window.Topmost = State.TopMost; loading = false;
    }
    void ShowBeginnerGuide()
    {
        string guide;
        using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("BeginnerGuide.txt"))
        { if (stream == null) throw new InvalidDataException("入门指南资源缺失。"); using (var reader = new StreamReader(stream, Encoding.UTF8)) guide = reader.ReadToEnd(); }
        var dialog = new Window { Owner = Window, Title = "从零起步 · 第一天怎么学", Width = 740, Height = 650, MinWidth = 520, MinHeight = 420, WindowStartupLocation = WindowStartupLocation.CenterOwner, FontFamily = Window.FontFamily, Background = Brushes.White };
        var guideText = new TextBox { Text = guide, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(24), FontSize = 15, Padding = new Thickness(12), BorderThickness = new Thickness(0) };
        System.Windows.Automation.AutomationProperties.SetName(guideText, "零基础课程与完整示例"); dialog.Content = guideText;
        if (testMode) dialog.Show(); else dialog.ShowDialog();
    }
    void OpenPath(string path) { if (!Directory.Exists(path) && !File.Exists(path)) throw new FileNotFoundException("此电脑未找到资料目录：" + path); System.Diagnostics.Process.Start("explorer.exe", "\"" + path + "\""); }
    void RefreshAll() { RefreshToday(); RefreshMistakes(); RefreshStats(); RenderClock(); }
}
static class App
{
    [STAThread]
    public static int Main(string[] args)
    {
        try
        {
            if (args.Length > 0 && args[0] == "--selftest") return Verification.SelfTest(args.Length > 1 ? args[1] : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "selftest.txt"));
            if (args.Length > 1 && args[0] == "--verify-ui") return Verification.UI(args[1]);
            bool owns; using (var mutex = new Mutex(true, "Local\\YG.YunnanExam.Desktop", out owns))
            {
                if (!owns) { MessageBox.Show("云南省考助手已在运行，请从任务栏打开。", "拾光·云南省考"); return 0; }
                var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose }; var view = new StudyWindow(new DataStore(DataStore.DefaultFolder), false); app.Run(view.Window); return 0;
            }
        }
        catch (Exception error)
        {
            string file = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "startup-error.txt"); try { File.WriteAllText(file, error.ToString(), Encoding.UTF8); } catch { }
            if (args.Length == 0) MessageBox.Show(error.Message + "\n诊断见 startup-error.txt；未清空学习记录。", "省考助手启动诊断", MessageBoxButton.OK, MessageBoxImage.Error);
            return 1;
        }
    }
}

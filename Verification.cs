using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text.RegularExpressions;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;

static class Verification
{
    static bool Reject(Action action) { try { action(); return false; } catch (InvalidDataException) { return true; } }
    public static int SelfTest(string report)
    {
        var lines = new List<string>(); int pass = 0, fail = 0;
        Action<string, bool> check = (name, ok) => { lines.Add((ok ? "PASS " : "FAIL ") + name); if (ok) pass++; else fail++; };
        string root = Path.Combine(Path.GetTempPath(), "yunnan-selftest-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        try
        {
            var state = new AppState { PlanStart = "2027-01-01", ExamDate = "" };
            check("default study start is today and exam date stays empty", new AppState().PlanStart == Plan.Key(DateTime.Today) && string.IsNullOrEmpty(new AppState().ExamDate));
            check("new profile keeps all result collections empty", new AppState().Days.Count == 0 && new AppState().Mistakes.Count == 0 && new AppState().Reviews.Count == 0 && new AppState().Scores.Count == 0 && new AppState().BankAttempts.Count == 0 && new AppState().BankFavorites.Count == 0);
            check("zero start 84-day complete plan", Plan.Days.Length == 84 && Plan.Days.All(d => d.Goals.Length == 4 && d.Goals.All(g => !string.IsNullOrWhiteSpace(g))));
            check("day sequence contiguous", Plan.Days.Select(d => d.Index).SequenceEqual(Enumerable.Range(0, 84)));
            check("five ascending learning phases", Plan.Days.Select(d => d.Phase).Distinct().SequenceEqual(Enumerable.Range(0, 5)) && Plan.Days[0].Phase == 0 && Plan.Days[6].Phase == 0 && Plan.Days[7].Phase == 1 && Plan.Days[34].Phase == 1 && Plan.Days[35].Phase == 2 && Plan.Days[55].Phase == 2 && Plan.Days[56].Phase == 3 && Plan.Days[69].Phase == 3 && Plan.Days[70].Phase == 4);
            check("new install starts with no completion data", new AppState().Days.Count == 0 && Plan.Done(Plan.Day(new AppState(), DateTime.Today, false)) == 0);
            check("manual start keeps full learning route", Plan.Start(state) == new DateTime(2027, 1, 1) && Plan.Count(state) == 84 && Plan.Schedule(state).Length == 84);
            check("first day starts with a ratio lesson and three independent questions", Plan.Days[0].Goals[0].Contains("100万中60万→60%") && Plan.Days[0].Goals[0].Contains("独立完成3道不限时题"));
            check("first week has seven beginner lessons and no mock sets", Plan.Days.Take(7).All(d => d.Phase == 0 && !d.Title.Contains("全真") && !string.Join(" ", d.Goals).Contains("完整行测模拟") && !string.Join(" ", d.Goals).Contains("整套申论")));
            check("first week ends with light review and rest", Plan.Days[6].Title.Contains("轻量回顾") && string.Join(" ", Plan.Days[6].Goals).Contains("半天休息"));
            using (var guideStream = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("BeginnerGuide.txt"))
            using (var reader = new StreamReader(guideStream, Encoding.UTF8))
            {
                string guide = reader.ReadToEnd();
                check("embedded day-one lesson has worked example, independent tasks and answer feedback", guide.Contains("【DAY 01】比重：部分÷整体") && guide.Contains("完整示范") && guide.Contains("独立练习（3题") && guide.Contains("答案与反馈"));
                check("all seven first-week topics and final route are embedded", guide.Contains("【DAY 02】") && guide.Contains("【DAY 07】") && guide.Contains("第11—12周D71—84"));
            }
            state.ExamDate = "2027-03-25";
            check("official date reflows through exam-1 day", Plan.Count(state) == 83 && Plan.Start(state) == new DateTime(2027, 1, 1) && Plan.End(state) == new DateTime(2027, 3, 24));
            check("shorter route still starts with basics", Plan.Schedule(state)[0].Phase == 0 && Plan.Schedule(state)[0].Goals[0].Contains("比重") && Plan.Schedule(state).Select(d => d.Phase).SequenceEqual(Plan.Schedule(state).Select(d => d.Phase).OrderBy(p => p)));
            state.ExamDate = "2027-01-08";
            check("seven-day window only displays beginner lessons", Plan.Schedule(state).Length == 7 && Plan.Schedule(state).All(d => d.Phase == 0));
            state.ExamDate = "2027-02-26";
            check("56-day window stays before real-paper stage", Plan.Schedule(state).Length == 56 && Plan.Schedule(state).All(d => d.Phase < 3));
            state.ExamDate = "2027-03-12";
            check("70-day window starts mocks only after prior stages", Plan.Schedule(state).Length == 70 && Plan.Schedule(state).All(d => d.Phase < 4));
            state.ExamDate = "2027-03-27";
            var extended = Plan.Schedule(state);
            check("longer window inserts consolidation before papers and retains final phase", extended.Length == 85 && extended.Skip(56).First().Phase == 2 && extended.Last().Phase == 4);
            state.ExamDate = "2027-03-25";
            check("range validation rejects year over one year", Reject(() => { state.ExamDate = "2028-02-01"; Plan.Count(state); }));
            check("exam date must be later than the start", Reject(() => { state.ExamDate = "2027-01-01"; Plan.Count(state); }));
            state.ExamDate = "2027-03-25";
            check("empty week review reports only real saved counts", Plan.ReviewText(new AppState { PlanStart = "2027-01-01" }, new DateTime(2027, 1, 4)).Contains("0/0 项") && Plan.ReviewText(new AppState { PlanStart = "2027-01-01" }, new DateTime(2027, 1, 4)).Contains("不是掌握率"));
            state.ExamDate = "2027-03-25";
            check("three essay paper types change goal", Plan.Goal(Plan.Days[0], 1, 0).Contains("政策理解") && Plan.Goal(Plan.Days[0], 1, 1).Contains("服务群众") && Plan.Goal(Plan.Days[0], 1, 2).Contains("依法履职"));
            check("four beginner modules", Plan.Subjects.SequenceEqual(new[] { "行测学习", "申论学习", "理论常识", "回顾复述" }));
            var day = Plan.Day(state, new DateTime(2027, 2, 18), true); day.Tasks[0] = true; day.FocusMin = 25; day.Note = "今日记录·中文";
            Plan.Day(state, new DateTime(2027, 2, 19), true).Tasks[2] = true;
            check("task progress only counts explicit check-ins", Plan.Done(day) == 1 && day.FocusMin == 25);
            check("streak requires real study records", Plan.Streak(state, new DateTime(2027, 2, 20)) == 2);
            check("preview does not create unseen day", Plan.Day(state, new DateTime(2027, 3, 1), false) == null && state.Days.Count == 2);
            state.Mistakes.Add(new Mistake { Id = 1, Subject = "申论", Point = "概括遗漏要点", Why = "未回扣材料", Redo = "2027-02-21", Completed = true, ReviewCount = 1 });
            state.Reviews.Add(new Review { Week = "2027-02-15", Text = "周复盘" }); state.Scores.Add(new MockScore { Id = 1, Date = "2027-02-18", Subject = "申论", Score = 72.5, Minutes = 150 });
            check("single choice source answer records correctly", BankProgress.Record(state, "yn-2025-6", "A", "A", "2027-02-18T10:00:00", "言语理解") && state.BankAttempts.Count == 1);
            check("multi answer normalizes selected order", BankProgress.Record(state, "yn-2025-1", "BA", "AB", "2027-02-18T10:01:00", "政治理论") && state.BankAttempts[1].Chosen == "AB");
            check("multi answer rejects a missing option and creates source-linked review", !BankProgress.Record(state, "yn-2025-1", "A", "AB", "2027-02-18T10:02:00", "政治理论") && state.Mistakes.Any(m => m.BankQuestionId == "yn-2025-1" && !m.Completed));
            check("bank favorite toggles without duplicate source IDs", BankProgress.ToggleFavorite(state, "yn-2025-1") && !BankProgress.ToggleFavorite(state, "yn-2025-1") && state.BankFavorites.Count == 0);
            check("bank rejects malformed letters and unstable identifiers", Reject(() => BankProgress.Record(state, "yn-2025-1", "AZ", "AB", "now", "政治理论")) && Reject(() => BankProgress.Record(state, "", "A", "A", "now", "政治理论")));
            state.PlanStart = "2027-02-01"; var shorterHistory = Plan.Schedule(state);
            check("replanning preserves dated task, note, focus, mistake, review and score", shorterHistory.Length == Plan.Count(state) && state.Days.Count == 2 && day.Date == "2027-02-18" && day.Note == "今日记录·中文" && day.FocusMin == 25 && state.Mistakes.Count == 2 && state.Reviews[0].Text == "周复盘" && state.Scores[0].Score == 72.5);
            state.PlanStart = "2027-01-01";
            var store = new DataStore(Path.Combine(root, "profile")); store.Save(state); var copy = store.Load();
            check("JSON roundtrip task, note and focus", copy.Days[0].Tasks[0] && copy.Days[0].Note == "今日记录·中文" && copy.Days[0].FocusMin == 25);
            check("JSON roundtrip mistake, review and score", copy.Mistakes[0].Completed && copy.Reviews[0].Text == "周复盘" && copy.Scores[0].Score == 72.5);
            check("JSON roundtrip answer, wrong question and favorite", copy.BankAttempts.Count == 2 && copy.BankAttempts[1].Chosen == "A" && !copy.BankAttempts[1].Correct && copy.BankFavorites.Count == 0 && copy.Mistakes.Any(m => m.BankQuestionId == "yn-2025-1"));
            string legacy = Path.Combine(root, "legacy-no-bank-fields.json"); File.WriteAllText(legacy, "{\"Schema\":\"YG.YunnanExam.v1\",\"ExamDate\":\"\",\"PlanStart\":\"2027-01-01\",\"PaperType\":0,\"TopMost\":false,\"Days\":[],\"Mistakes\":[],\"Reviews\":[],\"Scores\":[]}", new UTF8Encoding(false)); var legacyState = StateJson.Read(legacy);
            check("legacy schema migrates absent question bank collections", legacyState.BankAttempts != null && legacyState.BankFavorites != null && legacyState.Days.Count == 0);
            copy.Days[0].Note = "second"; store.Save(copy);
            check("atomic backup previous valid state", StateJson.Read(store.FilePath + ".bak").Days[0].Note == "今日记录·中文");
            File.WriteAllText(store.FilePath, "broken JSON"); var recovered = store.Load();
            check("recover malformed primary safely", recovered.Days[0].Note == "今日记录·中文" && Directory.GetFiles(store.Folder, "*.corrupt-*").Length == 1 && store.RecoveryNotice != null);
            string exported = Path.Combine(root, "export.json"); store.Export(recovered, exported);
            check("export preserves provincial identity", StateJson.Read(exported).Schema == AppState.Identity);
            check("refuse export inside data folder", Reject(() => store.Export(recovered, store.FilePath + ".bak")));
            var incoming = new AppState(); incoming.Days.Add(new DayRecord { Date = Plan.Key(DateTime.Today), Note = "imported" }); store.Import(incoming);
            check("import retains original in separate backup", Directory.GetFiles(store.Folder, "before-import-*.json").Length == 1 && StateJson.Read(Directory.GetFiles(store.Folder, "before-import-*.json")[0]).Days[0].Note == "今日记录·中文");
            var bad = new AppState { Schema = "kaoyan" }; check("reject exam-prep backup", Reject(() => StateJson.Validate(bad)));
            bad = new AppState { PlanStart = "2027-02-30" }; check("reject invalid date", Reject(() => StateJson.Validate(bad)));
            bad = new AppState(); bad.Scores.Add(new MockScore { Id = 1, Date = "2027-02-18", Subject = "行测", Score = double.NaN, Minutes = 120 }); check("reject NaN score", Reject(() => StateJson.Validate(bad)));
            bad.Scores[0].Score = 101; check("reject score above 100", Reject(() => StateJson.Validate(bad)));
            bad.Scores[0].Score = 80; bad.Scores[0].Minutes = 0; check("reject invalid minutes", Reject(() => StateJson.Validate(bad)));
            double now = 0; var timer = new FocusClock(() => now); timer.Reset(1); timer.Start(); now = 30; timer.Pause(); now = 600;
            check("pause time not counted", timer.Display == "00:30"); timer.Start(); now = 629;
            check("resume remaining seconds", !timer.Tick() && timer.Display == "00:01"); now = 630;
            check("completion recorded only once", timer.Tick() && !timer.Tick());
            timer.Reset(150); check("essay mock timer preset", timer.Display == "150:00"); timer.Reset(120); check("xingce mock timer preset", timer.Display == "120:00");
            check("separate user data directory", DataStore.DefaultFolder.EndsWith("YG.YunnanExam", StringComparison.Ordinal) && !DataStore.DefaultFolder.Contains("Kaoyan"));
        }
        catch (Exception error) { fail++; lines.Add("FAIL exception " + error); }
        finally { try { Directory.Delete(root, true); } catch { } }
        lines.Add("RESULT pass=" + pass + " fail=" + fail); Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(report))); File.WriteAllLines(report, lines, new UTF8Encoding(false)); Console.WriteLine(lines.Last()); return fail == 0 ? 0 : 1;
    }
    static T FindVisual<T>(DependencyObject root) where T : DependencyObject
    { if (root == null) return null; var match = root as T; if (match != null) return match; for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) { var found = FindVisual<T>(VisualTreeHelper.GetChild(root, i)); if (found != null) return found; } return null; }
    static void Capture(Window window, string file)
    { window.UpdateLayout(); var image = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32); image.Render(window); var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image)); using (var stream = File.Create(file)) encoder.Save(stream); }
    static bool NoWriteOnClose(string folder)
    {
        var store = new DataStore(Path.Combine(folder, "untouched-profile-" + Guid.NewGuid().ToString("N")));
        var window = new StudyWindow(store, true).Window; window.Show(); window.Close();
        return !File.Exists(store.FilePath) && !Directory.Exists(store.Folder);
    }
    static string ReadLocal(Uri home, string relative)
    {
        var request = (HttpWebRequest)WebRequest.Create(new Uri(home, relative)); request.Timeout = 5000; request.ReadWriteTimeout = 5000;
        using (var response = (HttpWebResponse)request.GetResponse()) using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8)) return reader.ReadToEnd();
    }
    public static int UI(string outputFolder)
    {
        outputFolder = Path.GetFullPath(outputFolder); Directory.CreateDirectory(outputFolder);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }; var lines = new List<string>(); int pass = 0, fail = 0;
        Action<string, bool> check = (name, ok) => { lines.Add((ok ? "PASS " : "FAIL ") + name); if (ok) pass++; else fail++; };
        var data = new DataStore(Path.Combine(outputFolder, "isolated-profile-" + Guid.NewGuid().ToString("N").Substring(0, 8)));
        var view = new StudyWindow(data, true); var window = view.Window; string stage = "window load";
        Action<string> click = name => view.C<Button>(name).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Action<string> nav = name => view.C<RadioButton>(name).IsChecked = true;
        window.Loaded += async (sender, args) =>
        {
            try
            {
                await Task.Delay(200); window.UpdateLayout(); Capture(window, Path.Combine(outputFolder, "home-zero-start.png"));
                check("fresh window shows zero start", view.C<TextBlock>("MetricDone").Text == "0 / 4" && view.C<TextBlock>("MetricFocus").Text == "0" && view.State.Days.Count == 0 && view.State.Mistakes.Count == 0 && view.State.Scores.Count == 0);
                check("opening window has a direct Day01 guide control", view.C<Button>("TodayGuide").Visibility == Visibility.Visible && view.C<TextBlock>("TasksCaption").Text.Contains("认识考试") && Plan.Schedule(view.State)[0].Goals[0].Contains("比重"));
                check("window open and close without action creates no profile", NoWriteOnClose(outputFolder));
                check("fresh UI starts with an empty optional exam date", view.C<DatePicker>("ExamDatePicker").SelectedDate == null && Plan.Start(view.State) == DateTime.Today);
                check("desktop exposes offline knowledge and question bank", view.C<RadioButton>("NavBank") != null && view.C<Button>("OpenKnowledgeBank").Content.ToString().Contains("题库"));
                check("fresh UI has four actionable daily slots", view.C<ItemsControl>("TasksList").Items.Count == 4);
                check("fresh UI contains no score or mistake rows", view.C<ListBox>("ScoreList").Items.Count == 0 && view.C<ListBox>("MistakeList").Items.Count == 0);
                check("UI phase names match the requested learning order", Plan.Phases.SequenceEqual(new[] { "认识考试", "基础学习", "专项巩固", "真题训练", "考前模拟" }));
                check("default plan date range includes 84 days", Plan.End(view.State) == DateTime.Today.AddDays(83));
                nav("NavPlan"); await Task.Delay(100);
                int planCount = Plan.Count(view.State); check("beginner plan renders all 84 days", view.C<ListBox>("WeekList").Items.Count == planCount && planCount == 84);
                check("first day opens with ratio concept", view.C<ListBox>("WeekList").SelectedIndex == 0 && view.C<TextBlock>("PlanWeekTitle").Text.Contains("DAY 01") && view.C<Button>("OpenPapers").Visibility == Visibility.Collapsed);
                view.C<ComboBox>("PhaseFilter").SelectedIndex = 1; check("first beginner phase lists seven days only", view.C<ListBox>("WeekList").Items.Count == 7);
                view.C<ComboBox>("PhaseFilter").SelectedIndex = 2; check("basic-learning phase lists 28 days", view.C<ListBox>("WeekList").Items.Count == 28 && view.C<Button>("OpenPapers").Visibility == Visibility.Collapsed);
                view.C<ComboBox>("PhaseFilter").SelectedIndex = 3; check("specialist phase lists 21 days", view.C<ListBox>("WeekList").Items.Count == 21 && view.C<Button>("OpenPapers").Visibility == Visibility.Collapsed);
                view.C<ComboBox>("PhaseFilter").SelectedIndex = 4; check("real-paper stage exposes later entry for 14 days", view.C<ListBox>("WeekList").Items.Count == 14 && view.C<Button>("OpenPapers").Visibility == Visibility.Visible);
                view.C<ComboBox>("PhaseFilter").SelectedIndex = 0; check("full route can return to Day01", view.C<ListBox>("WeekList").SelectedIndex == 0);
                Capture(window, Path.Combine(outputFolder, "plan.png")); nav("NavToday"); await Task.Delay(100); window.UpdateLayout();
                CText(view, "TodayEyebrow").Text = CText(view, "TodayEyebrow").Text;
                view.C<TextBox>("DailyNote").Text = "Day01：先理解比重。";
                var container = view.C<ItemsControl>("TasksList").ItemContainerGenerator.ContainerFromIndex(0); var checkBox = FindVisual<CheckBox>(container);
                if (checkBox == null) throw new InvalidOperationException("Rendered first task checkbox missing");
                checkBox.IsChecked = true; checkBox.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, checkBox)); var saved = data.Load();
                check("first-day beginner item saves explicitly", Plan.Day(saved, DateTime.Today, false).Tasks[0] && Plan.Done(Plan.Day(saved, DateTime.Today, false)) == 1);
                check("intro display switch did not add learning", saved.Days.Count == 1 && saved.Days[0].FocusMin == 0);
                view.SelectDate(DateTime.Today.AddDays(-1)); view.C<TextBox>("DailyNote").Text = "昨日学习记录"; view.SelectDate(DateTime.Today); view.Flush(); saved = data.Load();
                check("note saved under actual date", Plan.Day(saved, DateTime.Today.AddDays(-1), false).Note == "昨日学习记录");
                nav("NavFocus"); click("XingceTimer"); check("xingce timer preset", view.C<TextBlock>("FocusTimer").Text == "120:00"); click("FocusStart"); await Task.Delay(300); click("FocusStart");
                check("pause does not fabricate minutes", Plan.Day(view.State, DateTime.Today, false).FocusMin == 0 && view.C<TextBlock>("FocusStatus").Text == "已暂停");
                click("ShenlunTimer"); check("essay timer preset", view.C<TextBlock>("FocusTimer").Text == "150:00"); Capture(window, Path.Combine(outputFolder, "focus.png"));
                view.State.Mistakes.Add(new Mistake { Id = 1, Subject = "行测·资料分析", Point = "验证隔离", Why = "分母", Redo = Plan.Key(DateTime.Today) }); nav("NavMistakes"); view.C<ListBox>("MistakeList").SelectedIndex = 0;
                click("Redo3"); check("mistake repeat +3", view.State.Mistakes[0].Redo == Plan.Key(DateTime.Today.AddDays(3)));
                click("Redo14"); check("mistake repeat +14", view.State.Mistakes[0].Redo == Plan.Key(DateTime.Today.AddDays(14)));
                click("MasterMistake"); check("mastered status persists", data.Load().Mistakes[0].Completed); Capture(window, Path.Combine(outputFolder, "mistakes.png"));
                nav("NavReview"); view.C<TextBox>("ScoreValue").Text = "65"; click("AddScore"); check("manual baseline mock score saved", data.Load().Scores.Count == 1);
                click("ReviewTemplate"); view.C<TextBox>("ReviewEditor").Text += "\r\n第一周从例题开始。"; string review = view.C<TextBox>("ReviewEditor").Text; view.C<ComboBox>("ReviewWeek").SelectedIndex = 1; view.Flush();
                check("weekly review autosaves", data.Load().Reviews.Any(r => r.Text == review)); Capture(window, Path.Combine(outputFolder, "stats.png"));
                nav("NavSettings"); int days = Plan.Count(view.State); var exam = DateTime.Today.AddDays(70); view.C<DatePicker>("ExamDatePicker").SelectedDate = exam; click("SaveExamDate");
                check("self-set exam date ends route the day before and preserves records", Plan.Count(view.State) == 70 && view.State.Days.Count == 2 && view.State.Mistakes.Count == 1 && view.State.Reviews.Count == 1 && view.State.Scores.Count == 1 && Plan.End(view.State) == DateTime.Today.AddDays(69));
                view.C<ListBox>("WeekList").SelectedIndex = 56; check("self-set reflow still gates papers until Day57", view.C<Button>("OpenPapers").Visibility == Visibility.Visible);
                view.C<DatePicker>("ExamDatePicker").SelectedDate = null; click("SaveExamDate"); check("clearing date restores 84 days and preserves all records", Plan.Count(view.State) == 84 && view.State.Days.Count == 2 && view.State.Mistakes.Count == 1 && view.State.Reviews.Count == 1 && view.State.Scores.Count == 1);
                view.C<ComboBox>("PaperTypeCombo").SelectedIndex = 2; check("essay type persists", data.Load().PaperType == 2);
                view.C<CheckBox>("KeepOnTop").IsChecked = true; view.C<CheckBox>("KeepOnTop").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); check("topmost persists", data.Load().TopMost); window.Topmost = false;
                Capture(window, Path.Combine(outputFolder, "settings.png")); window.Width = 1000; window.Height = 660; await Task.Delay(100); Capture(window, Path.Combine(outputFolder, "settings-1000x660.png"));
                check("minimum window renders", window.ActualWidth == 1000 && window.ActualHeight == 660);
                nav("NavToday"); click("TodayGuide");
                var guideWindow = Application.Current.Windows.Cast<Window>().FirstOrDefault(w => w != window && w.Title.Contains("第一天"));
                var guideReader = guideWindow == null ? null : guideWindow.Content as TextBox;
                check("first-day guide opens from home with example, practice and answers", guideReader != null && guideReader.Text.Contains("60÷100") && guideReader.Text.Contains("独立练习（3题") && guideReader.Text.Contains("答案与反馈"));
                if (guideWindow != null) { Capture(guideWindow, Path.Combine(outputFolder, "day01-guide.png")); guideWindow.Close(); }
                Capture(window, Path.Combine(outputFolder, "home-after-isolated-tests.png"));
                check("province store isolated from exam app", !data.Folder.Contains("Kaoyan") && data.Load().Schema == AppState.Identity);
                stage = "local offline knowledge bank";
                using (var server = new BankHost(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "knowledge-bank"), () => new BankStateSnapshot { attempts = new List<BankAttempt>(), favorites = new List<string>() }, (request, answer, subject) => new BankAnswerResponse { ok = true, correct = true, answer = answer, message = subject }, id => new BankFavoriteResponse { ok = true, favorite = true, message = id }))
                {
                    string home = ReadLocal(server.Home, ""), script = ReadLocal(server.Home, "app.js"), bundle = ReadLocal(server.Home, "bank-data.js"), manifest = ReadLocal(server.Home, "assets/manifest.json");
                    check("offline bank is loopback-only", server.Home.Host == "127.0.0.1");
                    check("offline bank serves usable content and practice data", home.Contains("知识" ) && script.Contains("renderPractice") && bundle.Contains("政治理论") && bundle.Contains("questionCount"));
                    check("offline bank serves deduplicated image manifest", manifest.Contains("upload.gkzhenti.cn") && manifest.Length > 1000);
                }
            }
            catch (Exception error) { fail++; lines.Add("FAIL UI at " + stage + ": " + error); }
            finally { lines.Add("RESULT pass=" + pass + " fail=" + fail); File.WriteAllLines(Path.Combine(outputFolder, "ui-verification.txt"), lines, new UTF8Encoding(false)); try { window.Close(); } catch { } try { if (Directory.Exists(data.Folder)) Directory.Delete(data.Folder, true); } catch { } app.Shutdown(fail == 0 ? 0 : 1); }
        };
        return app.Run(window);
    }
    static TextBlock CText(StudyWindow view, string name) { return view.C<TextBlock>(name); }
}

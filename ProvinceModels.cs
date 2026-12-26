using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

[DataContract]
public sealed class DayRecord
{
    [DataMember] public string Date { get; set; }
    [DataMember] public bool[] Tasks { get; set; }
    [DataMember] public int FocusMin { get; set; }
    [DataMember] public string Note { get; set; }
    public DayRecord() { Tasks = new bool[4]; Note = ""; }
}
[DataContract]
public sealed class Mistake
{
    [DataMember] public int Id { get; set; }
    [DataMember] public string Subject { get; set; }
    [DataMember] public string Point { get; set; }
    [DataMember] public string Why { get; set; }
    [DataMember] public string Redo { get; set; }
    [DataMember] public bool Completed { get; set; }
    [DataMember] public int ReviewCount { get; set; }
    [DataMember] public string BankQuestionId { get; set; }
}
[DataContract]
public sealed class Review
{
    [DataMember] public string Week { get; set; }
    [DataMember] public string Text { get; set; }
}
[DataContract]
public sealed class MockScore
{
    [DataMember] public int Id { get; set; }
    [DataMember] public string Date { get; set; }
    [DataMember] public string Subject { get; set; }
    [DataMember] public double Score { get; set; }
    [DataMember] public int Minutes { get; set; }
    public string Summary { get { return Date + "  ·  " + Subject + "  " + Score.ToString("0.##", CultureInfo.InvariantCulture) + "/100  ·  " + Minutes + "分钟" + (Subject == "申论" ? "（自估分）" : ""); } }
}
[DataContract]
public sealed class BankAttempt
{
    [DataMember] public string QuestionId { get; set; }
    [DataMember] public string Chosen { get; set; }
    [DataMember] public string CorrectAnswer { get; set; }
    [DataMember] public bool Correct { get; set; }
    [DataMember] public string AnsweredAt { get; set; }
}

[DataContract]
sealed class BankQuestionIndex { [DataMember] public string id { get; set; } [DataMember] public string answer { get; set; } [DataMember] public string subject { get; set; } }
[DataContract]
sealed class BankRuntimeIndex { [DataMember] public List<BankQuestionIndex> questions { get; set; } }
[DataContract]
sealed class BankAnswerRequest { [DataMember] public string questionId { get; set; } [DataMember] public string chosen { get; set; } [DataMember] public string answeredAt { get; set; } }
[DataContract]
sealed class BankFavoriteRequest { [DataMember] public string questionId { get; set; } }
[DataContract]
sealed class BankAnswerResponse { [DataMember] public bool ok { get; set; } [DataMember] public bool correct { get; set; } [DataMember] public string answer { get; set; } [DataMember] public string message { get; set; } }
[DataContract]
sealed class BankFavoriteResponse { [DataMember] public bool ok { get; set; } [DataMember] public bool favorite { get; set; } [DataMember] public string message { get; set; } }
[DataContract]
sealed class BankStateSnapshot { [DataMember] public List<BankAttempt> attempts { get; set; } [DataMember] public List<string> favorites { get; set; } }
[DataContract]
public sealed class AppState
{
    public const string Identity = "YG.YunnanExam.v1";
    [DataMember] public string Schema { get; set; }
    [DataMember] public string ExamDate { get; set; }
    [DataMember] public string PlanStart { get; set; }
    [DataMember] public int PaperType { get; set; }
    [DataMember] public bool TopMost { get; set; }
    [DataMember] public List<DayRecord> Days { get; set; }
    [DataMember] public List<Mistake> Mistakes { get; set; }
    [DataMember] public List<Review> Reviews { get; set; }
    [DataMember] public List<MockScore> Scores { get; set; }
    [DataMember] public List<BankAttempt> BankAttempts { get; set; }
    [DataMember] public List<string> BankFavorites { get; set; }
    public AppState()
    {
        Schema = Identity; ExamDate = ""; PlanStart = Plan.Key(DateTime.Today); PaperType = 0;
        Days = new List<DayRecord>(); Mistakes = new List<Mistake>(); Reviews = new List<Review>(); Scores = new List<MockScore>(); BankAttempts = new List<BankAttempt>(); BankFavorites = new List<string>();
    }
}
static class BankProgress
{
    public static bool ValidLetters(string value) { return !string.IsNullOrEmpty(value) && value.Length <= 6 && value.All(ch => ch >= 'A' && ch <= 'F') && value.Distinct().Count() == value.Length; }
    static string Normalize(string value) { if (!ValidLetters(value)) throw new InvalidDataException("答案须为A—F的选项组合。"); return new string(value.OrderBy(ch => ch).ToArray()); }
    public static bool Record(AppState state, string questionId, string chosen, string correctAnswer, string answeredAt, string subject)
    {
        if (state == null || string.IsNullOrWhiteSpace(questionId) || questionId.Length > 128 || string.IsNullOrWhiteSpace(answeredAt) || answeredAt.Length > 64) throw new InvalidDataException("题库作答记录缺少题号或时间。");
        string selected = Normalize(chosen), correct = Normalize(correctAnswer); bool pass = string.Equals(selected, correct, StringComparison.Ordinal);
        var attempt = state.BankAttempts.FirstOrDefault(a => a.QuestionId == questionId);
        if (attempt == null) { if (state.BankAttempts.Count >= 100000) throw new InvalidDataException("题库答题记录已达上限。"); attempt = new BankAttempt { QuestionId = questionId }; state.BankAttempts.Add(attempt); }
        attempt.Chosen = selected; attempt.CorrectAnswer = correct; attempt.Correct = pass; attempt.AnsweredAt = answeredAt;
        var mistake = state.Mistakes.FirstOrDefault(m => m.BankQuestionId == questionId);
        if (!pass)
        {
            if (mistake == null) { if (state.Mistakes.Count >= 30000) throw new InvalidDataException("错题记录已达上限。"); mistake = new Mistake { Id = state.Mistakes.Select(m => m.Id).DefaultIfEmpty(0).Max() + 1, BankQuestionId = questionId, Subject = "行测·" + (subject ?? "综合"), Point = questionId + " · 题库复做" }; state.Mistakes.Add(mistake); }
            mistake.Why = "本次选择：" + selected + "；来源答案：" + correct + "；复习提示：先重做并核对题干依据，再安排独立复测。"; mistake.Redo = Plan.Key(DateTime.Today); mistake.Completed = false;
        }
        else if (mistake != null && !mistake.Completed) { mistake.Completed = true; mistake.ReviewCount++; }
        return pass;
    }
    public static bool ToggleFavorite(AppState state, string questionId)
    {
        if (state == null || string.IsNullOrWhiteSpace(questionId) || questionId.Length > 128) throw new InvalidDataException("题库收藏题号无效。");
        if (state.BankFavorites.Remove(questionId)) return false;
        if (state.BankFavorites.Count >= 100000) throw new InvalidDataException("题库收藏已达上限。");
        state.BankFavorites.Add(questionId); return true;
    }
}
public sealed class TrainingDay
{
    public int Index { get; set; }
    public int Phase { get; set; }
    public string Title { get; set; }
    public string[] Goals { get; set; }
}
static class Plan
{
    public static readonly string[] Subjects = { "行测学习", "申论学习", "理论常识", "回顾复述" };
    public static readonly string[] MistakeSubjects = { "行测·资料分析", "行测·言语理解", "行测·判断推理", "行测·数量关系", "政治理论/常识", "申论" };
    public static readonly string[] PaperNames = { "省州（市）级机关职位", "县乡级机关职位", "行政执法类职位" };
    public static readonly string[] Phases = { "认识考试", "基础学习", "专项巩固", "真题训练", "考前模拟" };
    public static readonly TrainingDay[] Days = BeginnerPlan.Build();
    public static string Key(DateTime date) { return date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); }
    public static DateTime Date(string value)
    {
        DateTime date;
        if (!DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date) || date.Year < 2000 || date.Year > 2100)
            throw new InvalidDataException("日期须为2000—2100年的 yyyy-MM-dd。");
        return date;
    }
    public static DateTime Start(AppState state) { return Date(state.PlanStart); }
    public static int Count(AppState state)
    {
        int days = string.IsNullOrWhiteSpace(state.ExamDate) ? Days.Length : (Date(state.ExamDate) - Start(state)).Days;
        if (days < 1 || days > 366) throw new InvalidDataException("考试日须晚于学习起点，且相隔不超过366天。");
        return days;
    }
    public static DateTime End(AppState state) { return Start(state).AddDays(Count(state) - 1); }
    public static int Index(AppState state, DateTime day) { return Math.Max(0, Math.Min(Count(state) - 1, (day.Date - Start(state)).Days)); }
    public static TrainingDay[] Schedule(AppState state)
    {
        int count = Count(state);
        var route = new List<TrainingDay>(Math.Max(count, Days.Length));
        int baseCount = Math.Min(count, Days.Length);
        route.AddRange(Days.Take(baseCount));
        if (count > Days.Length)
        {
            // Extra time becomes repeated light consolidation before the real-paper and mock phases.
            int insertAt = Days.TakeWhile(d => d.Phase < 2).Count() + 1;
            for (int extra = 0; extra < count - Days.Length; extra++)
            {
                var source = Days[35 + extra % 21];
                route.Insert(insertAt + extra, new TrainingDay { Index = 0, Phase = 2, Title = "基础巩固缓冲：" + source.Title, Goals = new[] {
                    "从已学资料、言语、判断或数量中选1个薄弱点，复述规则并做5—10道练习；不引入未学题型",
                    "申论回看一题/一段，遮住参考要点复述材料依据；按所选卷类核对关注点",
                    "回顾1个自己读懂的理论/常识关键词及出处，不补造学习记录",
                    "写下本次确实卡住的步骤；安排轻量回顾与休息，不提前进入真题整卷或模拟"
                }});
            }
        }
        return route.Select((day, index) => new TrainingDay { Index = index, Phase = day.Phase, Title = day.Title, Goals = day.Goals }).ToArray();
    }
    public static DateTime Monday(DateTime day) { return day.Date.AddDays(-((int)day.DayOfWeek + 6) % 7); }
    public static DayRecord Day(AppState state, DateTime date, bool create)
    {
        var item = state.Days.FirstOrDefault(x => x.Date == Key(date));
        if (item == null && create) { item = new DayRecord { Date = Key(date) }; state.Days.Add(item); }
        return item;
    }
    public static int Done(DayRecord day) { return day == null ? 0 : day.Tasks.Count(x => x); }
    public static bool Learned(DayRecord day) { return day != null && (Done(day) > 0 || day.FocusMin > 0); }
    public static int Streak(AppState state, DateTime today)
    {
        DateTime d = Learned(Day(state, today, false)) ? today.Date : today.Date.AddDays(-1); int count = 0;
        while (Learned(Day(state, d, false))) { count++; d = d.AddDays(-1); }
        return count;
    }
    public static int Focus(AppState state, DateTime from, DateTime to) { return state.Days.Where(x => string.CompareOrdinal(x.Date, Key(from)) >= 0 && string.CompareOrdinal(x.Date, Key(to)) <= 0).Sum(x => x.FocusMin); }
    public static string ReviewText(AppState state, DateTime monday)
    {
        DateTime to = monday.AddDays(6); int done = 0, slots = 0;
        for (DateTime d = monday; d <= to && d <= DateTime.Today; d = d.AddDays(1)) { slots += 4; done += Done(Day(state, d, false)); }
        var scores = state.Scores.Where(s => string.CompareOrdinal(s.Date, Key(monday)) >= 0 && string.CompareOrdinal(s.Date, Key(to)) <= 0).Select(s => s.Summary);
        return "日历周复盘（周一—周日）：" + Key(monday) + " — " + Key(to) + "\r\n实际打卡任务：" + done + "/" + slots + " 项（未打卡不计完成；不是掌握率）\r\n真实专注时长：" + Focus(state, monday, to) + " 分钟\r\n用户录入模考：\r\n" + string.Join("\r\n", scores)
            + "\r\n\r\n一、行测最该提分的模块（正确率/用时/错因）\r\n\r\n二、申论得分点遗漏与材料依据\r\n\r\n三、下周三项重点\r\n1. \r\n2. \r\n3. \r\n\r\n训练只记真实完成量；保留睡眠，不用熬夜补课。";
    }
    public static string Goal(TrainingDay day, int index, int paper)
    {
        string goal = day.Goals[index];
        if (index == 1)
        {
            string tip = paper == 2 ? "执法场景、依法履职" : paper == 1 ? "基层治理、服务群众" : "综合分析、政策理解";
            goal += "；卷类侧重：" + tip;
        }
        return goal;
    }

}
static class StateJson
{
    public static AppState Read(string file)
    {
        if (new FileInfo(file).Length > 20 * 1024 * 1024) throw new InvalidDataException("备份超过20MB，请检查文件。");
        using (var stream = File.OpenRead(file)) { var data = (AppState)new DataContractJsonSerializer(typeof(AppState)).ReadObject(stream); Upgrade(data); Validate(data); return data; }
    }
    static void Upgrade(AppState state) { if (state == null) return; if (state.BankAttempts == null) state.BankAttempts = new List<BankAttempt>(); if (state.BankFavorites == null) state.BankFavorites = new List<string>(); }
    public static void Validate(AppState state)
    {
        if (state == null || state.Schema != AppState.Identity) throw new InvalidDataException("这不是云南省考助手备份，不能与考研版混用。");
        Plan.Date(state.PlanStart);
        if (!string.IsNullOrWhiteSpace(state.ExamDate)) Plan.Date(state.ExamDate);
        Plan.Count(state);
        if (state.PaperType < 0 || state.PaperType > 2) throw new InvalidDataException("申论卷类错误。");
        if (state.Days == null || state.Mistakes == null || state.Reviews == null || state.Scores == null || state.BankAttempts == null || state.BankFavorites == null) throw new InvalidDataException("备份字段不完整。");
        if (state.Days.Count > 40000 || state.Mistakes.Count > 30000 || state.Reviews.Count > 10000 || state.Scores.Count > 10000 || state.BankAttempts.Count > 100000 || state.BankFavorites.Count > 100000) throw new InvalidDataException("备份记录数量异常。");
        var days = new HashSet<string>(); foreach (var d in state.Days) { if (d == null) throw new InvalidDataException("空记录。"); Plan.Date(d.Date); if (!days.Add(d.Date) || d.Tasks == null || d.Tasks.Length != 4 || d.FocusMin < 0 || d.FocusMin > 1440 || (d.Note ?? "").Length > 200000) throw new InvalidDataException("学习记录异常。"); }
        var ids = new HashSet<int>(); foreach (var m in state.Mistakes) { if (m == null || m.Id < 1 || !ids.Add(m.Id) || string.IsNullOrWhiteSpace(m.Point) || (m.Point ?? "").Length > 5000 || (m.Why ?? "").Length > 200000 || m.ReviewCount < 0) throw new InvalidDataException("错题记录异常。"); Plan.Date(m.Redo); }
        var weeks = new HashSet<string>(); foreach (var r in state.Reviews) { if (r == null || !weeks.Add(r.Week) || (r.Text ?? "").Length > 200000) throw new InvalidDataException("复盘记录异常。"); if (Plan.Monday(Plan.Date(r.Week)) != Plan.Date(r.Week)) throw new InvalidDataException("复盘日期不是周一。"); }
        ids.Clear(); foreach (var s in state.Scores) { if (s == null || s.Id < 1 || !ids.Add(s.Id) || (s.Subject != "行测" && s.Subject != "申论") || double.IsNaN(s.Score) || double.IsInfinity(s.Score) || s.Score < 0 || s.Score > 100 || s.Minutes < 1 || s.Minutes > 600) throw new InvalidDataException("成绩或用时不正确。"); Plan.Date(s.Date); }
        var qids=new HashSet<string>(StringComparer.Ordinal); foreach(var a in state.BankAttempts) { if(a==null||string.IsNullOrWhiteSpace(a.QuestionId)||a.QuestionId.Length>128||!qids.Add(a.QuestionId)||!BankProgress.ValidLetters(a.Chosen)||!BankProgress.ValidLetters(a.CorrectAnswer)||string.IsNullOrWhiteSpace(a.AnsweredAt)||a.AnsweredAt.Length>64||a.Correct!=string.Equals(a.Chosen,a.CorrectAnswer,StringComparison.Ordinal)) throw new InvalidDataException("题库答题记录异常。"); }
        qids.Clear(); foreach(var id in state.BankFavorites) if(string.IsNullOrWhiteSpace(id)||id.Length>128||!qids.Add(id)) throw new InvalidDataException("题库收藏记录异常。");
    }
    public static byte[] Bytes(AppState state) { Validate(state); using (var ms = new MemoryStream()) { new DataContractJsonSerializer(typeof(AppState)).WriteObject(ms, state); return ms.ToArray(); } }
}
sealed class DataStore
{
    public static string DefaultFolder { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YG.YunnanExam"); } }
    public readonly string Folder;
    public string FilePath { get { return Path.Combine(Folder, "state.json"); } }
    public string RecoveryNotice { get; private set; }
    public DataStore(string folder) { Folder = folder; }
    public AppState Load()
    {
        bool primary = File.Exists(FilePath), backup = File.Exists(FilePath + ".bak");
        if (!primary && !backup) return new AppState();
        try { if (primary) return StateJson.Read(FilePath); } catch { }
        if (backup)
        {
            AppState recovered = null; try { recovered = StateJson.Read(FilePath + ".bak"); } catch { }
            if (recovered != null) { if (primary) File.Move(FilePath, FilePath + ".corrupt-" + Guid.NewGuid().ToString("N")); File.Copy(FilePath + ".bak", FilePath); RecoveryNotice = "已从上次有效备份恢复，异常原文件保留。"; return recovered; }
        }
        throw new InvalidDataException("学习记录无法读取，未覆盖原文件。请检查数据目录的备份。");
    }
    public void Save(AppState state)
    {
        byte[] bytes = StateJson.Bytes(state); Directory.CreateDirectory(Folder);
        string tmp = FilePath + ".tmp-" + Guid.NewGuid().ToString("N");
        try { using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { fs.Write(bytes, 0, bytes.Length); fs.Flush(true); } if (File.Exists(FilePath)) File.Replace(tmp, FilePath, FilePath + ".bak", true); else File.Move(tmp, FilePath); }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }
    public void Export(AppState state, string file)
    {
        string path = Path.GetFullPath(file);
        if (path.StartsWith(Path.GetFullPath(Folder).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("请导出到数据目录以外的位置。");
        string tmp = file + ".tmp-" + Guid.NewGuid().ToString("N");
        try { File.WriteAllBytes(tmp, StateJson.Bytes(state)); if (File.Exists(file)) File.Replace(tmp, file, null); else File.Move(tmp, file); } finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }
    public void Import(AppState state)
    {
        StateJson.Validate(state); Directory.CreateDirectory(Folder);
        if (File.Exists(FilePath)) File.Copy(FilePath, Path.Combine(Folder, "before-import-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".json"));
        Save(state);
    }
}
sealed class FocusClock
{
    readonly Func<double> source; double remaining, started;
    public int Minutes { get; private set; }
    public bool Running { get; private set; }
    public double Remaining { get { return Running ? Math.Max(0, remaining - (source() - started)) : remaining; } }
    public double Progress { get { return Math.Max(0, Math.Min(1, 1 - Remaining / (Minutes * 60.0))); } }
    public string Display { get { var t = TimeSpan.FromSeconds(Math.Ceiling(Remaining)); return ((int)t.TotalMinutes).ToString("00") + ":" + t.Seconds.ToString("00"); } }
    public FocusClock() : this(() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency) { }
    public FocusClock(Func<double> time) { source = time; Reset(25); }
    public void Reset(int minutes) { if (minutes < 1 || minutes > 180) throw new ArgumentOutOfRangeException("minutes"); Minutes = minutes; remaining = minutes * 60; Running = false; }
    public void Start() { if (Running) return; if (remaining <= 0) remaining = Minutes * 60; started = source(); Running = true; }
    public void Pause() { if (Running) { remaining = Remaining; Running = false; } }
    public bool Tick() { if (!Running || Remaining > 0) return false; remaining = 0; Running = false; return true; }
}

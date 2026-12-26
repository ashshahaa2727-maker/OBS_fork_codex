using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
namespace PersonalRecorder;
internal static class Program
{
    [STAThread] static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new MainWindow());
    }
}
public sealed class Preferences
{
    public string Folder { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Personal Recorder");
    public int Height { get; set; } = 1080;
    public int Fps { get; set; } = 60;
    public int Quality { get; set; } = 21;
    public bool SystemAudio { get; set; } = true;
    public bool Microphone { get; set; }
}
public sealed class MainWindow : Form
{
    static readonly Color Bg = Color.FromArgb(16, 20, 28), PanelColor = Color.FromArgb(27, 33, 45), Muted = Color.FromArgb(153, 168, 190), Accent = Color.FromArgb(104, 224, 185);
    readonly ComboBox monitor = new(), resolution = new(), fps = new(), quality = new();
    readonly CheckBox system = new() { Text = "Звук компьютера", Checked = true }, mic = new() { Text = "Микрофон", Checked = false };
    readonly Label status = new(), timerLabel = new(), folderLabel = new();
    readonly Button record = new(), folder = new(), open = new();
    readonly System.Windows.Forms.Timer timer = new() { Interval = 250 };
    readonly List<Control> settings = [];
    readonly string prefsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PersonalRecorder", "settings.json");
    readonly Preferences prefs;
    Recorder? recorder;
    bool busy, hotkeyRegistered;
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hwnd, int id);
    public MainWindow()
    {
        try { prefs = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(prefsPath)) ?? new(); } catch { prefs = new(); }
        Text = "Personal Recorder • RTX 5070";
        BackColor = Bg; ForeColor = Color.White;
        Font = new Font("Segoe UI", 10); StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(760, 850); MinimumSize = new Size(700, 880);
        AutoScaleMode = AutoScaleMode.Dpi;
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(28), ColumnCount = 1, RowCount = 9 };
        Controls.Add(root);
        Label Label(string text, int size, Color color) => new() { Text = text, Font = new Font("Segoe UI", size), ForeColor = color, AutoSize = true, Margin = new Padding(0,0,0,8) };
        root.Controls.Add(Label("PERSONAL RECORDER", 10, Accent));
        root.Controls.Add(Label("Твой экран. Твоя запись.", 25, Color.White));
        root.Controls.Add(Label("Ryzen 7 7800X3D  /  RTX 5070  /  32 ГБ", 10, Muted));
        var card = new TableLayoutPanel { BackColor = PanelColor, Padding = new Padding(18), Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, RowCount = 6, Margin = new Padding(0,16,0,16) };
        card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 43)); card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 57));
        root.Controls.Add(card);
        void AddRow(string caption, ComboBox combo, int row)
        {
            var label = Label(caption, 10, Muted); label.Anchor = AnchorStyles.Left; card.Controls.Add(label,0,row);
            combo.DropDownStyle = ComboBoxStyle.DropDownList; combo.Dock = DockStyle.Fill; combo.Margin = new Padding(5,4,0,10);
            combo.BackColor = Bg; combo.ForeColor = Color.White; combo.FlatStyle = FlatStyle.Flat;
            card.Controls.Add(combo,1,row); settings.Add(combo);
        }
        AddRow("Экран", monitor,0);
        foreach(var s in Screen.AllScreens) monitor.Items.Add($"{(s.Primary ? "Основной" : "Монитор")} · {s.Bounds.Width}×{s.Bounds.Height}");
        monitor.SelectedIndex = Math.Max(0, Array.FindIndex(Screen.AllScreens, s => s.Primary));
        AddRow("Размер видео",resolution,1); resolution.Items.AddRange(["1080p", "1440p", "Исходный"]); resolution.SelectedIndex = prefs.Height == 1440 ? 1 : prefs.Height == 2160 ? 2 : 0;
        AddRow("Частота кадров",fps,2); fps.Items.AddRange(["60 FPS", "30 FPS"]); fps.SelectedIndex = prefs.Fps == 30 ? 1 : 0;
        AddRow("Качество NVENC H.264",quality,3); quality.Items.AddRange(["Баланс · CQ 21", "Высокое · CQ 18", "Компактно · CQ 26"]); quality.SelectedIndex = prefs.Quality == 18 ? 1 : prefs.Quality == 26 ? 2 : 0;
        system.Checked = prefs.SystemAudio; mic.Checked = prefs.Microphone;
        foreach(var c in new[]{system,mic}) { c.AutoSize = true; c.Margin = new Padding(0,12,0,6); settings.Add(c); }
        card.Controls.Add(system,0,4); card.Controls.Add(mic,1,4);
        var note = Label("Звук берётся с устройств Windows по умолчанию.\nПодключи наушники, если записываешь микрофон.",9,Muted);
        note.Margin = new Padding(0,10,0,0); card.Controls.Add(note,0,5); card.SetColumnSpan(note,2);
        var destination = new TableLayoutPanel { ColumnCount = 2, Dock = DockStyle.Fill, AutoSize = true, Margin = new Padding(0,0,0,14) };
        destination.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100)); destination.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,120));
        folderLabel.Text = prefs.Folder; folderLabel.AutoEllipsis = true; folderLabel.Dock = DockStyle.Fill; folderLabel.ForeColor = Muted;
        StyleButton(folder,"Папка…",false); folder.Click += (_,_) => { using var dialog = new FolderBrowserDialog { SelectedPath = prefs.Folder }; if(dialog.ShowDialog() == DialogResult.OK) { prefs.Folder = dialog.SelectedPath; folderLabel.Text = prefs.Folder; Save(); } };
        destination.Controls.Add(folderLabel,0,0); destination.Controls.Add(folder,1,0); settings.Add(folder); root.Controls.Add(destination);
        timerLabel.Text = "00:00:00"; timerLabel.Font = new Font("Consolas",36); timerLabel.AutoSize = true; timerLabel.Anchor = AnchorStyles.None; timerLabel.Margin = new Padding(0,5,0,5); root.Controls.Add(timerLabel);
        StyleButton(record,"●   Начать запись",true); record.Height = 56; record.Dock = DockStyle.Fill; record.Click += async (_,_) => await Toggle(); root.Controls.Add(record);
        status.Text = "Готово · Ctrl + Shift + F9 — начать / остановить"; status.AutoSize = true; status.ForeColor = Muted; status.Margin = new Padding(0,12,0,12); status.MaximumSize = new Size(690,0); root.Controls.Add(status);
        StyleButton(open,"Открыть записи ↗",false); open.Click += (_,_) => { try { Directory.CreateDirectory(prefs.Folder); Process.Start(new ProcessStartInfo(prefs.Folder) { UseShellExecute = true }); } catch(Exception e) { ShowError(e); } }; root.Controls.Add(open);
        timer.Tick += async (_,_) => { if(recorder == null || busy) return; timerLabel.Text = recorder.Clock.Elapsed.ToString(@"hh\:mm\:ss"); if(recorder.HasExited) { status.Text = "Захват остановился. Сохраняю запись…"; await Toggle(); } };
        FormClosing += (_, e) => { if(recorder != null || busy) { e.Cancel = true; status.Text = "Сначала останови запись и дождись сохранения."; } else Save(); };
        Shown += (_,_) => { hotkeyRegistered = RegisterHotKey(Handle,1,0x4000 | 0x0002 | 0x0004, (uint)Keys.F9); if(!hotkeyRegistered) status.Text = "Готово · горячая клавиша занята, используй кнопку"; };
        FormClosed += (_,_) => { if(hotkeyRegistered) UnregisterHotKey(Handle,1); timer.Dispose(); };
    }
    static void StyleButton(Button b,string text,bool primary)
    {
        b.Text = text; b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderSize = 0; b.BackColor = primary ? Accent : PanelColor;
        b.ForeColor = primary ? Bg : Color.White; b.AutoSize = true; b.Padding = new Padding(12,7,12,7); b.Cursor = Cursors.Hand;
    }
    void Save()
    {
        prefs.Height = resolution.SelectedIndex switch {1=>1440,2=>2160,_=>1080}; prefs.Fps = fps.SelectedIndex == 1 ? 30 : 60;
        prefs.Quality = quality.SelectedIndex switch {1=>18,2=>26,_=>21}; prefs.SystemAudio=system.Checked; prefs.Microphone=mic.Checked;
        try { Directory.CreateDirectory(Path.GetDirectoryName(prefsPath)!); File.WriteAllText(prefsPath,JsonSerializer.Serialize(prefs)); } catch { /* A read-only profile must not prevent recording. */ }
    }
    void ShowError(Exception e) => MessageBox.Show(this, e.Message,"Personal Recorder",MessageBoxButtons.OK,MessageBoxIcon.Error);
    async Task Toggle()
    {
        if(busy) return; busy=true; record.Enabled=false;
        try
        {
            if(recorder == null)
            {
                Save(); foreach(var c in settings) c.Enabled=false;
                status.Text="Проверка NVENC и запуск захвата…";
                var bounds=Screen.AllScreens[monitor.SelectedIndex].Bounds;
                var next = new Recorder();
                try { await next.Start(new(bounds.X,bounds.Y,bounds.Width,bounds.Height,prefs.Fps,resolution.SelectedIndex==2?bounds.Height:prefs.Height,prefs.Quality,prefs.SystemAudio,prefs.Microphone,prefs.Folder)); }
                catch(Exception e) { throw new IOException(e.Message + (string.IsNullOrEmpty(next.RecoveryFolder)?"":"\nДиагностика: " + next.RecoveryFolder),e); }
                recorder=next; record.Text="■   Остановить и сохранить"; record.BackColor=Color.FromArgb(245,125,133);
                status.Text="Идёт запись · Ctrl + Shift + F9 — остановить"; timer.Start();
            }
            else
            {
                timer.Stop(); status.Text="Сохраняю MP4… Не закрывай программу.";
                var current=recorder;
                try { string path=await current.Stop(); status.Text="Сохранено: " + Path.GetFileName(path); }
                catch(Exception e) { throw new IOException(e.Message+"\nИсходники сохранены: "+current.RecoveryFolder,e); }
                finally { recorder=null; record.Text="●   Начать запись"; record.BackColor=Accent; }
            }
        }
        catch(Exception e) { status.Text="Ошибка · подробности в сообщении"; ShowError(e); }
        finally { busy=false; record.Enabled=true; foreach(var c in settings) c.Enabled=recorder==null; }
    }
    protected override void WndProc(ref Message m)
    {
        if(m.Msg==0x0312 && m.WParam.ToInt32()==1) { _ = Toggle(); return; }
        base.WndProc(ref m);
    }
}

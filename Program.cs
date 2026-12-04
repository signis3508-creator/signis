using System.Diagnostics;
using System.Reflection;
using System.Text;

namespace LiveAudioRecorder;

internal static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}

internal sealed class MainForm : Form
{
    readonly Color bg = Color.FromArgb(15, 23, 42);
    readonly Color panel = Color.FromArgb(25, 37, 59);
    readonly Color accent = Color.FromArgb(59, 130, 246);
    readonly TextBox url = new();
    readonly TextBox folder = new();
    readonly ComboBox format = new();
    readonly ComboBox split = new();
    readonly ComboBox startMode = new();
    readonly Button record = new();
    readonly Button stop = new();
    readonly Label status = new();
    readonly Label elapsed = new();
    readonly Label currentFile = new();
    readonly TextBox log = new();
    readonly System.Windows.Forms.Timer timer = new();
    Process? ffmpeg;
    DateTime started;
    string ffmpegPath = "";
    string outputFolder = "";
    bool stopping;

    public MainForm()
    {
        Text = "Live Audio Recorder";
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(760, 650);
        MinimumSize = new Size(700, 610);
        BackColor = bg;
        ForeColor = Color.White;
        Font = new Font("Segoe UI", 10);
        BuildUi();
        Shown += (_, _) => InitializeFfmpeg();
        FormClosing += (_, _) => StopRecording();
        timer.Interval = 1000;
        timer.Tick += (_, _) => UpdateElapsed();
        timer.Start();
    }

    void BuildUi()
    {
        var header = new Panel { Dock = DockStyle.Top, Height = 92, BackColor = Color.FromArgb(20, 32, 53) };
        Controls.Add(header);
        var title = new Label { Text = "LIVE AUDIO RECORDER", Font = new Font("Segoe UI", 19, FontStyle.Bold), ForeColor = Color.White, AutoSize = true, Location = new Point(25, 17) };
        header.Controls.Add(title);
        header.Controls.Add(new Label { Text = "M3U8 라이브 오디오를 PC에서 직접 녹음합니다", ForeColor = Color.FromArgb(160, 180, 205), AutoSize = true, Location = new Point(28, 54) });

        var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(24), AutoScroll = true };
        Controls.Add(body);
        int y = 18;
        AddLabel(body, "M3U8 주소", 0, y);
        url.SetBounds(0, y + 27, 690, 38);
        StyleText(url); url.PlaceholderText = "https://.../playlist.m3u8";
        body.Controls.Add(url); y += 82;

        AddLabel(body, "저장 폴더", 0, y);
        folder.SetBounds(0, y + 27, 570, 38);
        StyleText(folder); folder.Text = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic) + "\\LiveRecordings";
        body.Controls.Add(folder);
        var browse = MakeButton("찾아보기", 580, y + 27, 110, 38, panel);
        browse.Click += (_, _) => { using var d = new FolderBrowserDialog(); d.SelectedPath = folder.Text; if (d.ShowDialog() == DialogResult.OK) folder.Text = d.SelectedPath; };
        body.Controls.Add(browse); y += 84;

        AddLabel(body, "녹음 설정", 0, y);
        format.SetBounds(0, y + 27, 215, 38);
        format.DropDownStyle = ComboBoxStyle.DropDownList;
        format.Items.AddRange(new object[] { "AAC (원본 우선 복사)", "MP3 (320 kbps)" });
        format.SelectedIndex = 0; StyleCombo(format); body.Controls.Add(format);

        split.SetBounds(235, y + 27, 215, 38);
        split.DropDownStyle = ComboBoxStyle.DropDownList;
        split.Items.AddRange(new object[] { "분할 안 함", "30분마다 분할", "1시간마다 분할", "2시간마다 분할" });
        split.SelectedIndex = 2; StyleCombo(split); body.Controls.Add(split);

        startMode.SetBounds(470, y + 27, 220, 38);
        startMode.DropDownStyle = ComboBoxStyle.DropDownList;
        startMode.Items.AddRange(new object[] { "현재 실시간 지점부터", "재생목록의 과거 구간부터" });
        startMode.SelectedIndex = 0; StyleCombo(startMode); body.Controls.Add(startMode);
        y += 90;

        var note = new Label {
            Text = "※ 과거 구간 녹음은 서버의 M3U8 재생목록에 남아 있는 구간만 가능합니다. 이미 만료된 구간이나 DRM으로 보호된 스트림은 녹음할 수 없습니다.",
            ForeColor = Color.FromArgb(160, 180, 205), AutoSize = false, Width = 690, Height = 42, Location = new Point(0, y)
        };
        body.Controls.Add(note); y += 58;

        record.SetBounds(0, y, 335, 48); record.Text = "●  녹음 시작";
        record.BackColor = accent; record.ForeColor = Color.White; record.FlatStyle = FlatStyle.Flat; record.FlatAppearance.BorderSize = 0;
        record.Font = new Font("Segoe UI", 11, FontStyle.Bold);
        record.Click += (_, _) => StartRecording(); body.Controls.Add(record);
        stop.SetBounds(355, y, 335, 48); stop.Text = "■  녹음 중지";
        stop.BackColor = Color.FromArgb(71, 85, 105); stop.ForeColor = Color.White; stop.FlatStyle = FlatStyle.Flat; stop.FlatAppearance.BorderSize = 0;
        stop.Font = new Font("Segoe UI", 11, FontStyle.Bold); stop.Enabled = false;
        stop.Click += (_, _) => StopRecording(); body.Controls.Add(stop); y += 68;

        var statusPanel = new Panel { Location = new Point(0, y), Size = new Size(690, 82), BackColor = panel };
        body.Controls.Add(statusPanel);
        status.SetBounds(16, 12, 300, 25); status.Text = "준비됨"; status.ForeColor = Color.FromArgb(134, 239, 172); statusPanel.Controls.Add(status);
        elapsed.SetBounds(16, 43, 250, 25); elapsed.Text = "녹음 시간  00:00:00"; elapsed.ForeColor = Color.White; statusPanel.Controls.Add(elapsed);
        currentFile.SetBounds(330, 12, 340, 52); currentFile.Text = "출력 파일: -"; currentFile.ForeColor = Color.FromArgb(190, 205, 225); currentFile.AutoEllipsis = true; statusPanel.Controls.Add(currentFile);
        y += 96;

        AddLabel(body, "작업 로그", 0, y);
        log.SetBounds(0, y + 27, 690, 115); log.Multiline = true; log.ReadOnly = true; log.ScrollBars = ScrollBars.Vertical;
        log.BackColor = Color.FromArgb(9, 15, 27); log.ForeColor = Color.FromArgb(190, 205, 225); log.BorderStyle = BorderStyle.FixedSingle;
        log.Font = new Font("Consolas", 9); body.Controls.Add(log);
        Log("프로그램이 시작되었습니다. FFmpeg 내장 파일 확인 중...");
    }

    void AddLabel(Control parent, string text, int x, int y) =>
        parent.Controls.Add(new Label { Text = text, Location = new Point(x, y), AutoSize = true, ForeColor = Color.FromArgb(210, 222, 240), Font = new Font("Segoe UI", 9, FontStyle.Bold) });

    void StyleText(TextBox t) { t.BackColor = Color.FromArgb(9, 15, 27); t.ForeColor = Color.White; t.BorderStyle = BorderStyle.FixedSingle; t.Font = new Font("Segoe UI", 10); }
    void StyleCombo(ComboBox c) { c.BackColor = Color.FromArgb(9, 15, 27); c.ForeColor = Color.White; c.FlatStyle = FlatStyle.Flat; c.Font = new Font("Segoe UI", 9); }
    Button MakeButton(string text, int x, int y, int w, int h, Color color) => new() { Text = text, Location = new Point(x, y), Size = new Size(w, h), BackColor = color, ForeColor = Color.White, FlatStyle = FlatStyle.Flat };

    void InitializeFfmpeg()
    {
        try
        {
            string? existing = Path.Combine(AppContext.BaseDirectory, "ffmpeg.exe");
            if (File.Exists(existing)) { ffmpegPath = existing; Log("외부 폴더의 FFmpeg를 사용합니다."); return; }
            using Stream? s = Assembly.GetExecutingAssembly().GetManifestResourceStream("LiveAudioRecorder.ffmpeg.exe");
            if (s == null) { Log("FFmpeg 내장 파일이 없습니다. 클라우드 빌드 과정을 먼저 완료해 주세요."); status.Text = "빌드 파일 확인 필요"; return; }
            ffmpegPath = Path.Combine(Path.GetTempPath(), "LiveAudioRecorder_ffmpeg.exe");
            using var fs = new FileStream(ffmpegPath, FileMode.Create, FileAccess.Write, FileShare.Read);
            s.CopyTo(fs);
            Log("내장 FFmpeg 준비 완료.");
        }
        catch (Exception ex) { Log("FFmpeg 준비 오류: " + ex.Message); }
    }

    void StartRecording()
    {
        if (ffmpeg != null && !ffmpeg.HasExited) return;
        string address = url.Text.Trim();
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https"))
        { MessageBox.Show("올바른 HTTP/HTTPS M3U8 주소를 입력해 주세요."); return; }
        if (string.IsNullOrWhiteSpace(ffmpegPath) || !File.Exists(ffmpegPath))
        { MessageBox.Show("FFmpeg가 준비되지 않았습니다. 빌드 안내를 확인해 주세요."); return; }

        outputFolder = folder.Text.Trim();
        if (outputFolder.Length == 0) { MessageBox.Show("저장 폴더를 지정해 주세요."); return; }
        Directory.CreateDirectory(outputFolder);
        string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        bool mp3 = format.SelectedIndex == 1;
        string ext = mp3 ? "mp3" : "aac";
        string output = Path.Combine(outputFolder, "Live_" + stamp + (split.SelectedIndex == 0 ? "." + ext : "_%03d." + ext));
        int startIndex = startMode.SelectedIndex == 1 ? 0 : -1;

        var args = new StringBuilder();
        args.Append("-hide_banner -nostdin -y -loglevel info ");
        args.Append("-reconnect 1 -reconnect_streamed 1 -reconnect_delay_max 10 ");
        args.Append($"-live_start_index {startIndex} -i \"{address}\" ");
        args.Append("-map 0:a:0 -vn ");
        if (mp3) args.Append("-c:a libmp3lame -b:a 320k ");
        else args.Append("-c:a copy ");
        if (split.SelectedIndex == 0) args.Append($"\"{output}\"");
        else
        {
            int seconds = split.SelectedIndex == 1 ? 1800 : split.SelectedIndex == 2 ? 3600 : 7200;
            args.Append($"-f segment -segment_time {seconds} -reset_timestamps 1 -segment_format {(mp3 ? "mp3" : "adts")} \"{output}\"");
        }

        try
        {
            var psi = new ProcessStartInfo(ffmpegPath, args.ToString()) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
            ffmpeg = new Process { StartInfo = psi, EnableRaisingEvents = true };
            ffmpeg.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) BeginInvoke(new Action(() => ParseLog(e.Data))); };
            ffmpeg.Exited += (_, _) => BeginInvoke(new Action(() =>
            {
                if (!stopping) { status.Text = "녹음 종료 또는 연결 끊김"; Log("FFmpeg 프로세스가 종료되었습니다. 주소/네트워크를 확인해 주세요."); }
                record.Enabled = true; stop.Enabled = false;
            }));
            ffmpeg.Start(); ffmpeg.BeginErrorReadLine(); ffmpeg.BeginOutputReadLine();
            started = DateTime.Now; stopping = false;
            record.Enabled = false; stop.Enabled = true;
            status.Text = "녹음 중"; status.ForeColor = Color.FromArgb(134, 239, 172);
            currentFile.Text = "출력 폴더: " + outputFolder;
            Log("녹음을 시작했습니다. 연결이 끊기면 FFmpeg 재접속을 시도합니다.");
        }
        catch (Exception ex) { Log("시작 오류: " + ex.Message); MessageBox.Show(ex.Message); }
    }

    void ParseLog(string line)
    {
        if (line.Contains("Opening '") || line.Contains("Output #0")) Log(line);
        if (line.Contains("Error") || line.Contains("error") || line.Contains("Invalid")) Log(line);
    }

    void StopRecording()
    {
        try
        {
            if (ffmpeg != null && !ffmpeg.HasExited)
            {
                stopping = true;
                ffmpeg.Kill(true);
                ffmpeg.WaitForExit(2500);
                Log("녹음을 중지했습니다.");
            }
        }
        catch { }
        record.Enabled = true; stop.Enabled = false;
        if (status.IsHandleCreated) status.Text = "중지됨";
    }

    void UpdateElapsed()
    {
        if (ffmpeg != null && !ffmpeg.HasExited)
        {
            var t = DateTime.Now - started;
            elapsed.Text = $"녹음 시간  {t:hh\\:mm\\:ss}";
            try
            {
                var newest = Directory.GetFiles(outputFolder).OrderByDescending(File.GetLastWriteTime).FirstOrDefault();
                if (newest != null) currentFile.Text = "현재 파일: " + Path.GetFileName(newest) + " (" + new FileInfo(newest).Length / 1024 / 1024 + " MB)";
            } catch { }
        }
    }

    void Log(string message)
    {
        if (log.IsDisposed) return;
        if (log.InvokeRequired) { log.BeginInvoke(new Action(() => Log(message))); return; }
        log.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
    }
}

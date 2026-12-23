using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace CatiaAICADCAM
{
    public class MainForm : Form
    {
        private AppConfig _cfg;
        private string _imagePath = "";
        private string _lastAptPath = "";
        private string _lastError = "";
        private PartProjectSpec _lastSpec = null;

        // Top controls
        private ComboBox _cmbController;
        private ComboBox _cmbZZero;
        private TextBox _txtProgNum;
        private TextBox _txtOutDir;
        private CheckBox _chkCatiaProcess;
        private Label _lblStatus;

        // Left controls
        private ComboBox _cmbPreset;
        private TextBox _txtPrompt;
        private PictureBox _picPreview;
        private Label _lblImageInfo;
        private ComboBox _cmbAiPreset;
        private TextBox _txtApiBase;
        private TextBox _txtApiKey;
        private TextBox _txtModel;
        private TextBox _txtVisionBase;
        private TextBox _txtVisionKey;
        private TextBox _txtVisionModel;

        private Button _btnAiGenerate;
        private Button _btnCopyPrompt;
        private Button _btnPasteJson;
        private Button _btnRunCatia;
        private Button _btnRepair;

        // Right controls
        private TabControl _tabs;
        private TextBox _txtJson;
        private TextBox _txtGCode;
        private TextBox _txtLog;
        private TextBox _txtCatScript;

        public MainForm()
        {
            _cfg = AppConfig.Load();
            InitializeUi();
            LoadConfigToUi();
            LoadPresetsList();
        }

        private void InitializeUi()
        {
            Text = "CatiaAICADCAM — CATIA V5R20 智能建模·加工·G代码工作台 (Fanuc / 广数GSK)";
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            Size = new Size(1360, 850);
            MinimumSize = new Size(1120, 700);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Microsoft YaHei UI", 9F);
            AllowDrop = true;
            DragEnter += OnFormDragEnter;
            DragDrop += OnFormDragDrop;

            // === TOP BAR ===
            var topPanel = new Panel { Dock = DockStyle.Top, Height = 52, BackColor = Color.FromArgb(242, 245, 249), Padding = new Padding(8, 6, 8, 6) };
            int tx = 10;

            var btnConn = new Button { Text = "连接/启动 CATIA", Left = tx, Top = 10, Width = 120, Height = 30, BackColor = Color.FromArgb(30, 102, 200), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
            btnConn.Click += (s, e) => TestCatiaConnection();
            topPanel.Controls.Add(btnConn);
            tx += 128;

            topPanel.Controls.Add(new Label { Text = "数控系统:", Left = tx, Top = 16, Width = 62 }); tx += 64;
            _cmbController = new ComboBox { Left = tx, Top = 12, Width = 175, DropDownStyle = ComboBoxStyle.DropDownList };
            _cmbController.Items.AddRange(new object[] {
                "FANUC_MILL (法兰克3轴铣)",
                "GSK_MILL (广数/凯恩帝铣)",
                "FANUC_LATHE (法兰克车床)",
                "GSK_LATHE (广数/凯恩帝车)"
            });
            _cmbController.SelectedIndexChanged += (s, e) => SaveUiToConfig();
            topPanel.Controls.Add(_cmbController); tx += 183;

            topPanel.Controls.Add(new Label { Text = "Z0基准:", Left = tx, Top = 16, Width = 52 }); tx += 54;
            _cmbZZero = new ComboBox { Left = tx, Top = 12, Width = 120, DropDownStyle = ComboBoxStyle.DropDownList };
            _cmbZZero.Items.AddRange(new object[] { "top (顶面Z0)", "bottom (底面Z0)" });
            _cmbZZero.SelectedIndexChanged += (s, e) => SaveUiToConfig();
            topPanel.Controls.Add(_cmbZZero); tx += 128;

            topPanel.Controls.Add(new Label { Text = "程序号:", Left = tx, Top = 16, Width = 48 }); tx += 50;
            _txtProgNum = new TextBox { Left = tx, Top = 13, Width = 62, Text = "O0001" };
            topPanel.Controls.Add(_txtProgNum); tx += 70;

            _chkCatiaProcess = new CheckBox { Text = "同步生成CATProcess", Left = tx, Top = 15, Width = 148, Checked = true };
            topPanel.Controls.Add(_chkCatiaProcess); tx += 152;

            topPanel.Controls.Add(new Label { Text = "输出目录:", Left = tx, Top = 16, Width = 62 }); tx += 64;
            _txtOutDir = new TextBox { Left = tx, Top = 13, Width = 160 };
            topPanel.Controls.Add(_txtOutDir); tx += 165;

            var btnBrowseOut = new Button { Text = "...", Left = tx, Top = 12, Width = 30, Height = 26 };
            btnBrowseOut.Click += (s, e) =>
            {
                using (var fbd = new FolderBrowserDialog())
                {
                    fbd.SelectedPath = _txtOutDir.Text;
                    if (fbd.ShowDialog() == DialogResult.OK)
                    {
                        _txtOutDir.Text = fbd.SelectedPath;
                        SaveUiToConfig();
                    }
                }
            };
            topPanel.Controls.Add(btnBrowseOut); tx += 36;

            var btnOpenOut = new Button { Text = "打开目录", Left = tx, Top = 12, Width = 72, Height = 26 };
            btnOpenOut.Click += (s, e) =>
            {
                try
                {
                    Directory.CreateDirectory(_txtOutDir.Text);
                    Process.Start("explorer.exe", _txtOutDir.Text);
                }
                catch (Exception ex) { MessageBox.Show(ex.Message); }
            };
            topPanel.Controls.Add(btnOpenOut);

            // === STATUS BAR ===
            var statusPanel = new Panel { Dock = DockStyle.Bottom, Height = 28, BackColor = Color.FromArgb(235, 238, 243) };
            _lblStatus = new Label { Text = "就绪 | 支持 DeepSeek API / 视觉识图 API / 免 Key 模式 | 请先确认已打开或可启动 CATIA V5R20", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(10, 0, 0, 0) };
            statusPanel.Controls.Add(_lblStatus);

            // === MAIN SPLIT ===
            var split = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1, SplitterWidth = 6 };

            // --- LEFT PANEL ---
            var leftScroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(10), BackColor = Color.FromArgb(249, 250, 252) };
            int ly = 10;
            int cw = 468;

            // Preset selector
            var lblPre = new Label { Text = "快速演示预设（点选加载即测）：", Left = 12, Top = ly + 4, Width = 220, Font = new Font(Font, FontStyle.Bold) };
            leftScroll.Controls.Add(lblPre);
            _cmbPreset = new ComboBox { Left = 236, Top = ly, Width = 244, DropDownStyle = ComboBoxStyle.DropDownList };
            _cmbPreset.SelectedIndexChanged += OnPresetChanged;
            leftScroll.Controls.Add(_cmbPreset);
            ly += 36;

            // User natural language description
            leftScroll.Controls.Add(new Label { Text = "1. 输入零件描述与加工要求（支持自然语言）：", Left = 12, Top = ly, Width = cw, Font = new Font(Font, FontStyle.Bold) });
            ly += 22;
            _txtPrompt = new TextBox
            {
                Left = 12, Top = ly, Width = cw, Height = 106, Multiline = true, ScrollBars = ScrollBars.Vertical,
                Text = "做一个100x80x20mm的铝合金安装板，中心铣一个50x36深8mm四角R5的圆角矩形型腔，四角对称打4个直径8mm通孔（中心距76x56）。需要顶面面铣、型腔粗精铣和四角钻孔加工，输出G代码。"
            };
            leftScroll.Controls.Add(_txtPrompt);
            ly += 114;

            // Image upload area
            var grpImg = new GroupBox { Text = "2. 工程图纸 / 零件照片（可选，支持直接拖入窗口）", Left = 12, Top = ly, Width = cw, Height = 98 };
            _picPreview = new PictureBox { Left = 10, Top = 22, Width = 96, Height = 66, BorderStyle = BorderStyle.FixedSingle, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.White };
            grpImg.Controls.Add(_picPreview);
            _lblImageInfo = new Label { Text = "未选择图片（传图可用视觉 API 或免 Key 网页 AI）", Left = 116, Top = 22, Width = 340, Height = 34, ForeColor = Color.DimGray };
            grpImg.Controls.Add(_lblImageInfo);
            var btnPickImg = new Button { Text = "选择图片...", Left = 116, Top = 58, Width = 108, Height = 28 };
            btnPickImg.Click += OnPickImage;
            grpImg.Controls.Add(btnPickImg);
            var btnClearImg = new Button { Text = "清除图片", Left = 232, Top = 58, Width = 92, Height = 28 };
            btnClearImg.Click += (s, e) => ClearImage();
            grpImg.Controls.Add(btnClearImg);
            leftScroll.Controls.Add(grpImg);
            ly += 106;

            // AI Settings Group
            var grpAi = new GroupBox { Text = "3. AI 接口配置（DeepSeek API + 可选视觉API / 或免Key直接跳过）", Left = 12, Top = ly, Width = cw, Height = 222 };
            int ay = 24;
            grpAi.Controls.Add(new Label { Text = "接口预设:", Left = 10, Top = ay + 3, Width = 72 });
            _cmbAiPreset = new ComboBox { Left = 84, Top = ay, Width = 195, DropDownStyle = ComboBoxStyle.DropDownList };
            _cmbAiPreset.Items.AddRange(new object[] { "DeepSeek", "通义千问 (DashScope)", "硅基流动 (SiliconFlow)", "自定义 OpenAI 兼容" });
            _cmbAiPreset.SelectedIndexChanged += OnAiPresetChanged;
            grpAi.Controls.Add(_cmbAiPreset);

            var btnSaveCfg = new Button { Text = "保存配置", Left = 372, Top = ay - 1, Width = 84, Height = 26 };
            btnSaveCfg.Click += (s, e) => { SaveUiToConfig(); AppendLog("配置已保存到 config.json。"); };
            grpAi.Controls.Add(btnSaveCfg);
            ay += 30;

            grpAi.Controls.Add(new Label { Text = "Base URL:", Left = 10, Top = ay + 3, Width = 72 });
            _txtApiBase = new TextBox { Left = 84, Top = ay, Width = 372 };
            grpAi.Controls.Add(_txtApiBase);
            ay += 28;

            grpAi.Controls.Add(new Label { Text = "模型名称:", Left = 10, Top = ay + 3, Width = 72 });
            _txtModel = new TextBox { Left = 84, Top = ay, Width = 148 };
            grpAi.Controls.Add(_txtModel);
            grpAi.Controls.Add(new Label { Text = "API Key:", Left = 240, Top = ay + 3, Width = 58 });
            _txtApiKey = new TextBox { Left = 300, Top = ay, Width = 156, UseSystemPasswordChar = true };
            grpAi.Controls.Add(_txtApiKey);
            ay += 32;

            grpAi.Controls.Add(new Label { Text = "── 视觉识图兼容接口（传图时若主接口为 DeepSeek 自动切换）──", Left = 10, Top = ay, Width = 446, ForeColor = Color.SteelBlue });
            ay += 22;

            grpAi.Controls.Add(new Label { Text = "视觉URL:", Left = 10, Top = ay + 3, Width = 72 });
            _txtVisionBase = new TextBox { Left = 84, Top = ay, Width = 372 };
            grpAi.Controls.Add(_txtVisionBase);
            ay += 28;

            grpAi.Controls.Add(new Label { Text = "视觉模型:", Left = 10, Top = ay + 3, Width = 72 });
            _txtVisionModel = new TextBox { Left = 84, Top = ay, Width = 148 };
            grpAi.Controls.Add(_txtVisionModel);
            grpAi.Controls.Add(new Label { Text = "视觉Key:", Left = 240, Top = ay + 3, Width = 58 });
            _txtVisionKey = new TextBox { Left = 300, Top = ay, Width = 156, UseSystemPasswordChar = true };
            grpAi.Controls.Add(_txtVisionKey);
            ay += 30;

            grpAi.Controls.Add(new Label { Text = "提示：无 API Key 请直接点下方【免Key模式】按钮零成本使用！", Left = 10, Top = ay, Width = 446, ForeColor = Color.DarkGreen });
            leftScroll.Controls.Add(grpAi);
            ly += 230;

            // Action Buttons
            _btnAiGenerate = new Button { Text = "AI 生成建模与加工方案 (API)", Left = 12, Top = ly, Width = 224, Height = 38, BackColor = Color.FromArgb(45, 118, 210), ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Font = new Font(Font, FontStyle.Bold) };
            _btnAiGenerate.Click += OnAiGenerateClick;
            leftScroll.Controls.Add(_btnAiGenerate);

            _btnCopyPrompt = new Button { Text = "免Key：复制提示词", Left = 244, Top = ly, Width = 124, Height = 38, BackColor = Color.FromArgb(240, 173, 78), ForeColor = Color.Black, FlatStyle = FlatStyle.Flat };
            _btnCopyPrompt.Click += OnCopyKeylessPrompt;
            leftScroll.Controls.Add(_btnCopyPrompt);

            _btnPasteJson = new Button { Text = "粘贴导入方案", Left = 376, Top = ly, Width = 104, Height = 38, BackColor = Color.FromArgb(230, 236, 245), FlatStyle = FlatStyle.Flat };
            _btnPasteJson.Click += OnPasteJsonFromClipboard;
            leftScroll.Controls.Add(_btnPasteJson);
            ly += 46;

            _btnRunCatia = new Button
            {
                Text = "▶ 一键在 CATIA V5R20 建模 + 生成加工 + 输出 G 代码",
                Left = 12, Top = ly, Width = cw, Height = 46,
                BackColor = Color.FromArgb(32, 148, 86), ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat, Font = new Font("Microsoft YaHei UI", 10.5F, FontStyle.Bold)
            };
            _btnRunCatia.Click += OnRunInCatiaClick;
            leftScroll.Controls.Add(_btnRunCatia);
            ly += 54;

            _btnRepair = new Button { Text = "报错自动修复（用 API 修复 / 免Key复制纠错提示词）", Left = 12, Top = ly, Width = cw, Height = 32, BackColor = Color.FromArgb(248, 236, 236), ForeColor = Color.DarkRed, FlatStyle = FlatStyle.Flat };
            _btnRepair.Click += OnRepairClick;
            leftScroll.Controls.Add(_btnRepair);

            split.Panel1.Controls.Add(leftScroll);

            // --- RIGHT PANEL (TABS) ---
            _tabs = new TabControl { Dock = DockStyle.Fill };

            // Tab 1: JSON Plan
            var tabJson = new TabPage("工程方案 (JSON 可直接改参数)");
            var jsonBar = new Panel { Dock = DockStyle.Top, Height = 34, Padding = new Padding(6, 4, 6, 4) };
            var btnFmtJson = new Button { Text = "格式化 JSON", Left = 6, Top = 4, Width = 100, Height = 26 };
            btnFmtJson.Click += (s, e) =>
            {
                try
                {
                    string clean = JsonFormatter.ExtractJsonBlock(_txtJson.Text);
                    _txtJson.Text = JsonFormatter.Format(clean);
                }
                catch (Exception ex) { MessageBox.Show(ex.Message); }
            };
            var btnSaveJson = new Button { Text = "保存方案...", Left = 112, Top = 4, Width = 92, Height = 26 };
            btnSaveJson.Click += (s, e) =>
            {
                using (var sfd = new SaveFileDialog { Filter = "JSON 文件|*.json", FileName = "part_plan.json" })
                {
                    if (sfd.ShowDialog() == DialogResult.OK)
                        File.WriteAllText(sfd.FileName, _txtJson.Text, Encoding.UTF8);
                }
            };
            var btnLoadJson = new Button { Text = "打开方案...", Left = 210, Top = 4, Width = 92, Height = 26 };
            btnLoadJson.Click += (s, e) =>
            {
                using (var ofd = new OpenFileDialog { Filter = "JSON 文件|*.json|所有文件|*.*" })
                {
                    if (ofd.ShowDialog() == DialogResult.OK)
                        _txtJson.Text = File.ReadAllText(ofd.FileName, Encoding.UTF8);
                }
            };
            jsonBar.Controls.AddRange(new Control[] { btnFmtJson, btnSaveJson, btnLoadJson });
            _txtJson = new TextBox { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Both, WordWrap = false, Font = new Font("Consolas", 9.5F) };
            tabJson.Controls.Add(_txtJson);
            tabJson.Controls.Add(jsonBar);

            // Tab 2: G-Code Preview
            var tabGCode = new TabPage("G 代码预览 (.nc)");
            var gcBar = new Panel { Dock = DockStyle.Top, Height = 34, Padding = new Padding(6, 4, 6, 4) };
            var btnCopyGc = new Button { Text = "复制 G 代码", Left = 6, Top = 4, Width = 96, Height = 26 };
            btnCopyGc.Click += (s, e) => { if (!string.IsNullOrEmpty(_txtGCode.Text)) { Clipboard.SetText(_txtGCode.Text); SetStatus("G 代码已复制到剪贴板。"); } };
            var btnSaveGc = new Button { Text = "另存为 .nc...", Left = 108, Top = 4, Width = 100, Height = 26 };
            btnSaveGc.Click += (s, e) =>
            {
                using (var sfd = new SaveFileDialog { Filter = "NC G代码|*.nc;*.tap;*.txt", FileName = "program.nc" })
                {
                    if (sfd.ShowDialog() == DialogResult.OK)
                        File.WriteAllText(sfd.FileName, _txtGCode.Text, Encoding.ASCII);
                }
            };
            var btnRepost = new Button { Text = "按当前系统/Z0基准重新后处理", Left = 214, Top = 4, Width = 210, Height = 26, BackColor = Color.FromArgb(232, 244, 255) };
            btnRepost.Click += OnRepostGCodeClick;
            gcBar.Controls.AddRange(new Control[] { btnCopyGc, btnSaveGc, btnRepost });
            _txtGCode = new TextBox { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Both, WordWrap = false, ReadOnly = false, Font = new Font("Consolas", 10F), BackColor = Color.FromArgb(25, 28, 34), ForeColor = Color.FromArgb(220, 240, 220) };
            tabGCode.Controls.Add(_txtGCode);
            tabGCode.Controls.Add(gcBar);

            // Tab 3: Execution Log
            var tabLog = new TabPage("执行日志");
            _txtLog = new TextBox { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Both, ReadOnly = true, Font = new Font("Consolas", 9.5F) };
            tabLog.Controls.Add(_txtLog);

            // Tab 4: CATScript Source
            var tabScript = new TabPage("CATScript 宏源码");
            var scBar = new Panel { Dock = DockStyle.Top, Height = 34, Padding = new Padding(6, 4, 6, 4) };
            var btnCopySc = new Button { Text = "复制宏源码", Left = 6, Top = 4, Width = 96, Height = 26 };
            btnCopySc.Click += (s, e) => { if (!string.IsNullOrEmpty(_txtCatScript.Text)) Clipboard.SetText(_txtCatScript.Text); };
            scBar.Controls.Add(btnCopySc);
            _txtCatScript = new TextBox { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Both, WordWrap = false, Font = new Font("Consolas", 9.5F) };
            tabScript.Controls.Add(_txtCatScript);
            tabScript.Controls.Add(scBar);

            _tabs.TabPages.AddRange(new TabPage[] { tabJson, tabGCode, tabLog, tabScript });
            split.Panel2.Controls.Add(_tabs);

            Controls.Add(split);
            Controls.Add(topPanel);
            Controls.Add(statusPanel);

            // Set SplitterDistance AFTER controls are added & layout sized so WinForms never clamps it to default 150px!
            Load += (s, e) =>
            {
                try
                {
                    split.Panel1MinSize = 480;
                    split.Panel2MinSize = 420;
                    int targetDist = 515;
                    if (split.Width > 950)
                        split.SplitterDistance = targetDist;
                }
                catch { }
            };
        }

        private string SelectedControllerCode()
        {
            if (_cmbController.SelectedIndex == 1) return "GSK_MILL";
            if (_cmbController.SelectedIndex == 2) return "FANUC_LATHE";
            if (_cmbController.SelectedIndex == 3) return "GSK_LATHE";
            return "FANUC_MILL";
        }

        private string SelectedZZeroMode()
        {
            return _cmbZZero.SelectedIndex == 1 ? "bottom" : "top";
        }

        private void LoadConfigToUi()
        {
            _txtApiBase.Text = _cfg.ApiBaseUrl;
            _txtApiKey.Text = _cfg.ApiKey;
            _txtModel.Text = _cfg.TextModel;
            _txtVisionBase.Text = _cfg.VisionBaseUrl;
            _txtVisionKey.Text = _cfg.VisionApiKey;
            _txtVisionModel.Text = _cfg.VisionModel;
            _txtProgNum.Text = string.IsNullOrWhiteSpace(_cfg.ProgramNumber) ? "O0001" : _cfg.ProgramNumber;
            _txtOutDir.Text = _cfg.OutputDir;
            _chkCatiaProcess.Checked = _cfg.GenerateCatiaProcess;

            if (_cfg.Controller == "GSK_MILL") _cmbController.SelectedIndex = 1;
            else if (_cfg.Controller == "FANUC_LATHE") _cmbController.SelectedIndex = 2;
            else if (_cfg.Controller == "GSK_LATHE") _cmbController.SelectedIndex = 3;
            else _cmbController.SelectedIndex = 0;

            _cmbZZero.SelectedIndex = (_cfg.ZZeroMode == "bottom") ? 1 : 0;

            if (_cfg.ProviderPreset == "通义千问 (DashScope)") _cmbAiPreset.SelectedIndex = 1;
            else if (_cfg.ProviderPreset == "硅基流动 (SiliconFlow)") _cmbAiPreset.SelectedIndex = 2;
            else if (_cfg.ProviderPreset == "自定义 OpenAI 兼容") _cmbAiPreset.SelectedIndex = 3;
            else _cmbAiPreset.SelectedIndex = 0;
        }

        private void SaveUiToConfig()
        {
            if (_cfg == null) return;
            _cfg.ProviderPreset = _cmbAiPreset.SelectedItem != null ? _cmbAiPreset.SelectedItem.ToString() : "DeepSeek";
            _cfg.ApiBaseUrl = _txtApiBase.Text.Trim();
            _cfg.ApiKey = _txtApiKey.Text.Trim();
            _cfg.TextModel = _txtModel.Text.Trim();
            _cfg.VisionBaseUrl = _txtVisionBase.Text.Trim();
            _cfg.VisionApiKey = _txtVisionKey.Text.Trim();
            _cfg.VisionModel = _txtVisionModel.Text.Trim();
            _cfg.Controller = SelectedControllerCode();
            _cfg.ZZeroMode = SelectedZZeroMode();
            _cfg.ProgramNumber = _txtProgNum.Text.Trim();
            _cfg.OutputDir = _txtOutDir.Text.Trim();
            _cfg.GenerateCatiaProcess = _chkCatiaProcess.Checked;
            _cfg.Save();
        }

        private void OnAiPresetChanged(object sender, EventArgs e)
        {
            string sel = _cmbAiPreset.SelectedItem != null ? _cmbAiPreset.SelectedItem.ToString() : "";
            if (sel == "DeepSeek")
            {
                _txtApiBase.Text = "https://api.deepseek.com/v1";
                _txtModel.Text = "deepseek-chat";
            }
            else if (sel.StartsWith("通义千问"))
            {
                _txtApiBase.Text = "https://dashscope.aliyuncs.com/compatible-mode/v1";
                _txtModel.Text = "qwen-max";
            }
            else if (sel.StartsWith("硅基流动"))
            {
                _txtApiBase.Text = "https://api.siliconflow.cn/v1";
                _txtModel.Text = "deepseek-ai/DeepSeek-V3";
            }
        }

        private void LoadPresetsList()
        {
            _cmbPreset.Items.Clear();
            _cmbPreset.Items.Add("-- 选择内置案例 --");
            string presetDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "presets");
            if (Directory.Exists(presetDir))
            {
                var files = Directory.GetFiles(presetDir, "*.json");
                Array.Sort(files);
                foreach (string f in files)
                    _cmbPreset.Items.Add(Path.GetFileName(f));
            }
            _cmbPreset.SelectedIndex = 0;
        }

        private void OnPresetChanged(object sender, EventArgs e)
        {
            if (_cmbPreset.SelectedIndex <= 0) return;
            string fname = _cmbPreset.SelectedItem.ToString();
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "presets", fname);
            if (!File.Exists(path)) return;
            string json = File.ReadAllText(path, Encoding.UTF8);
            _txtJson.Text = json;
            try
            {
                var spec = JsonFormatter.DeserializeProject(json);
                if (!string.IsNullOrEmpty(spec.description))
                    _txtPrompt.Text = spec.description;
                if (spec.machine_type == "lathe_2axis")
                    _cmbController.SelectedIndex = SelectedControllerCode().StartsWith("GSK") ? 3 : 2;
                else
                    _cmbController.SelectedIndex = SelectedControllerCode().StartsWith("GSK") ? 1 : 0;
                _tabs.SelectedIndex = 0;
                SetStatus("已加载预设案例: " + fname + "，可直接点绿色按钮在 CATIA 中运行！");
            }
            catch { }
        }

        private void OnFormDragEnter(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
                e.Effect = DragDropEffects.Copy;
        }

        private void OnFormDragDrop(object sender, DragEventArgs e)
        {
            var files = (string[])e.Data.GetData(DataFormats.FileDrop);
            if (files != null && files.Length > 0)
            {
                string f = files[0];
                string ext = Path.GetExtension(f).ToLowerInvariant();
                if (ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".bmp" || ext == ".webp")
                    SetImage(f);
                else if (ext == ".json")
                {
                    _txtJson.Text = File.ReadAllText(f, Encoding.UTF8);
                    _tabs.SelectedIndex = 0;
                }
            }
        }

        private void OnPickImage(object sender, EventArgs e)
        {
            using (var ofd = new OpenFileDialog { Filter = "图片文件|*.png;*.jpg;*.jpeg;*.bmp;*.webp" })
            {
                if (ofd.ShowDialog() == DialogResult.OK)
                    SetImage(ofd.FileName);
            }
        }

        private void SetImage(string path)
        {
            try
            {
                _imagePath = path;
                if (_picPreview.Image != null) _picPreview.Image.Dispose();
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read))
                    _picPreview.Image = Image.FromStream(fs);
                _lblImageInfo.Text = Path.GetFileName(path) + " (" + (new FileInfo(path).Length / 1024) + " KB)";
                _lblImageInfo.ForeColor = Color.DarkBlue;
            }
            catch (Exception ex) { MessageBox.Show("加载图片失败: " + ex.Message); }
        }

        private void ClearImage()
        {
            _imagePath = "";
            if (_picPreview.Image != null) { _picPreview.Image.Dispose(); _picPreview.Image = null; }
            _lblImageInfo.Text = "未选择图片（传图可用视觉 API 或免 Key 网页 AI）";
            _lblImageInfo.ForeColor = Color.DimGray;
        }

        private void AppendLog(string msg)
        {
            if (InvokeRequired) { BeginInvoke(new Action<string>(AppendLog), msg); return; }
            _txtLog.AppendText(string.Format("[{0:HH:mm:ss}] {1}\r\n", DateTime.Now, msg));
        }

        private void SetStatus(string msg)
        {
            if (InvokeRequired) { BeginInvoke(new Action<string>(SetStatus), msg); return; }
            _lblStatus.Text = msg;
        }

        private void SetBusy(bool busy)
        {
            if (InvokeRequired) { BeginInvoke(new Action<bool>(SetBusy), busy); return; }
            _btnAiGenerate.Enabled = !busy;
            _btnRunCatia.Enabled = !busy;
            _btnRepair.Enabled = !busy;
            Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
        }

        private void TestCatiaConnection()
        {
            SetBusy(true);
            _tabs.SelectedIndex = 2;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    object catia = ComHelper.ConnectOrLaunchCatia(AppendLog);
                    string caption = Convert.ToString(ComHelper.GetProp(catia, "Caption"));
                    object sysCfg = ComHelper.GetProp(catia, "SystemConfiguration");
                    string ver = "V5R" + ComHelper.GetProp(sysCfg, "Release") + " SP" + ComHelper.GetProp(sysCfg, "ServicePack");
                    AppendLog("CATIA 连接正常！标题: " + caption + " | 版本: " + ver);
                    SetStatus("已连接 CATIA " + ver);
                }
                catch (Exception ex)
                {
                    AppendLog("连接 CATIA 失败: " + ex.Message);
                    SetStatus("连接 CATIA 失败");
                }
                finally { SetBusy(false); }
            });
        }

        private void OnCopyKeylessPrompt(object sender, EventArgs e)
        {
            SaveUiToConfig();
            string prompt = PromptAndAiClient.BuildKeylessPrompt(_txtPrompt.Text, SelectedControllerCode(), SelectedZZeroMode(), !string.IsNullOrEmpty(_imagePath));
            Clipboard.SetText(prompt);
            SetStatus("免 Key 工程提示词已复制到剪贴板！");
            MessageBox.Show(
                "已复制完整工程提示词到剪贴板！\r\n\r\n使用步骤：\r\n1. 打开任意网页版 AI（DeepSeek 网页版 / 豆包 / Kimi / ChatGPT / Gemini）；\r\n2. 粘贴发送（若需识图，把工程图/照片一并发给它）；\r\n3. 复制 AI 回复的 JSON，回到本软件点【粘贴导入方案】→【一键在 CATIA 执行】。",
                "免 Key 模式操作提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void OnPasteJsonFromClipboard(object sender, EventArgs e)
        {
            try
            {
                string clip = Clipboard.GetText();
                string extracted = JsonFormatter.ExtractJsonBlock(clip);
                var spec = JsonFormatter.DeserializeProject(extracted);
                _txtJson.Text = JsonFormatter.Format(extracted);
                _tabs.SelectedIndex = 0;
                if (spec.machine_type == "lathe_2axis")
                    _cmbController.SelectedIndex = SelectedControllerCode().StartsWith("GSK") ? 3 : 2;
                SetStatus("已导入 JSON 方案（零件: " + spec.part_name + "，特征: " + spec.features.Count + "，工序: " + spec.machining.Count + "）");
                AppendLog("从剪贴板导入方案成功: " + spec.part_name);
            }
            catch (Exception ex)
            {
                MessageBox.Show("剪贴板内容不是合法的 JSON 工程方案：\r\n" + ex.Message, "导入失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void OnAiGenerateClick(object sender, EventArgs e)
        {
            SaveUiToConfig();
            string userText = _txtPrompt.Text.Trim();
            if (string.IsNullOrEmpty(userText) && string.IsNullOrEmpty(_imagePath))
            {
                MessageBox.Show("请先输入零件描述或选择一张图纸/照片！");
                return;
            }
            string fullPrompt = "目标数控系统：" + SelectedControllerCode() + "，Z0基准：" + SelectedZZeroMode() + "\r\n用户需求：" + userText;

            SetBusy(true);
            _tabs.SelectedIndex = 2;
            SetStatus("正在请求 AI 生成参数化建模与加工方案...");

            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    string reply = PromptAndAiClient.CallChatCompletion(_cfg, fullPrompt, _imagePath, AppendLog);
                    string json = JsonFormatter.ExtractJsonBlock(reply);
                    var spec = JsonFormatter.DeserializeProject(json);
                    string formatted = JsonFormatter.Format(json);

                    BeginInvoke(new Action(() =>
                    {
                        _txtJson.Text = formatted;
                        _tabs.SelectedIndex = 0;
                        if (spec.machine_type == "lathe_2axis")
                            _cmbController.SelectedIndex = SelectedControllerCode().StartsWith("GSK") ? 3 : 2;
                        SetStatus("AI 方案生成成功！特征: " + spec.features.Count + " 个，加工工序: " + spec.machining.Count + " 道。可检查参数后点绿色按钮执行。");
                    }));
                    AppendLog("AI 生成 JSON 方案成功！零件: " + spec.part_name);
                }
                catch (Exception ex)
                {
                    AppendLog("AI 生成失败: " + ex.Message);
                    SetStatus("AI 生成失败");
                    BeginInvoke(new Action(() => MessageBox.Show(ex.Message, "AI 请求提示", MessageBoxButtons.OK, MessageBoxIcon.Warning)));
                }
                finally { SetBusy(false); }
            });
        }

        private void OnRunInCatiaClick(object sender, EventArgs e)
        {
            SaveUiToConfig();
            PartProjectSpec spec;
            try
            {
                spec = JsonFormatter.DeserializeProject(_txtJson.Text);
            }
            catch (Exception ex)
            {
                MessageBox.Show("右侧 JSON 工程方案格式有误，请先生成、粘贴或选择预设案例：\r\n" + ex.Message, "JSON 错误", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string outDir = string.IsNullOrWhiteSpace(_cfg.OutputDir)
                ? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "output")
                : _cfg.OutputDir;
            Directory.CreateDirectory(outDir);

            SetBusy(true);
            _tabs.SelectedIndex = 2;
            _lastError = "";
            SetStatus("正在 CATIA V5R20 中执行 3D 建模、加工工艺与 G 代码生成...");

            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    var res = PipelineRunner.ExecuteProject(spec, _cfg, outDir, AppendLog);
                    _lastSpec = spec;
                    _lastAptPath = res.AptPath;

                    BeginInvoke(new Action(() =>
                    {
                        _txtGCode.Text = res.GCodeContent;
                        _txtCatScript.Text = res.CatScriptContent;
                        _tabs.SelectedIndex = 1;
                        SetStatus(string.Format("全部完成！体积 {0:0.00} mm³ | G代码已保存: {1}", res.MeasuredVolumeMm3, Path.GetFileName(res.GCodePath)));
                    }));
                }
                catch (Exception ex)
                {
                    _lastError = ex.Message;
                    AppendLog("执行出错: " + ex.ToString());
                    SetStatus("CATIA 执行出错，可点击下方【报错自动修复】");
                    BeginInvoke(new Action(() => MessageBox.Show("CATIA 执行失败：\r\n" + ex.Message + "\r\n\r\n你可以点击【报错自动修复】让 AI 修正参数后重试。", "执行失败", MessageBoxButtons.OK, MessageBoxIcon.Error)));
                }
                finally { SetBusy(false); }
            });
        }

        private void OnRepostGCodeClick(object sender, EventArgs e)
        {
            SaveUiToConfig();
            try
            {
                PartProjectSpec spec = _lastSpec ?? JsonFormatter.DeserializeProject(_txtJson.Text);
                string gcode = GCodePostProcessor.GenerateGCode(spec, _lastAptPath, _cfg.Controller, _cfg.ZZeroMode, _cfg.ProgramNumber);
                _txtGCode.Text = gcode;
                string outDir = string.IsNullOrWhiteSpace(_cfg.OutputDir) ? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "output") : _cfg.OutputDir;
                Directory.CreateDirectory(outDir);
                string ncPath = Path.Combine(outDir, (spec.part_name ?? "Part") + "_" + _cfg.Controller + ".nc");
                File.WriteAllText(ncPath, gcode, Encoding.ASCII);
                SetStatus("已按 [" + _cfg.Controller + " / Z0=" + _cfg.ZZeroMode + "] 重新生成 G 代码: " + ncPath);
                AppendLog("重新后处理完成: " + ncPath);
            }
            catch (Exception ex) { MessageBox.Show("重新后处理失败: " + ex.Message); }
        }

        private void OnRepairClick(object sender, EventArgs e)
        {
            SaveUiToConfig();
            string err = string.IsNullOrEmpty(_lastError) ? "请检查并优化当前 JSON 建模与加工参数，确保在 CATIA V5R20 中无错执行。" : _lastError;
            string repairPrompt = PromptAndAiClient.BuildAutoRepairPrompt(_txtJson.Text, err);

            if (string.IsNullOrWhiteSpace(_cfg.ApiKey))
            {
                Clipboard.SetText(repairPrompt);
                MessageBox.Show("当前未填写 API Key，已将【纠错提示词】复制到剪贴板，发给网页版 AI 后粘回修复的 JSON 即可！", "免 Key 自动纠错", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            SetBusy(true);
            _tabs.SelectedIndex = 2;
            SetStatus("正在调用 AI 自动修复错误...");
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    string reply = PromptAndAiClient.CallChatCompletion(_cfg, repairPrompt, "", AppendLog);
                    string json = JsonFormatter.ExtractJsonBlock(reply);
                    JsonFormatter.DeserializeProject(json);
                    string formatted = JsonFormatter.Format(json);
                    BeginInvoke(new Action(() =>
                    {
                        _txtJson.Text = formatted;
                        _tabs.SelectedIndex = 0;
                        SetStatus("AI 已修复 JSON 方案，请重新点绿色按钮执行！");
                    }));
                }
                catch (Exception ex)
                {
                    AppendLog("自动修复失败: " + ex.Message);
                    SetStatus("自动修复失败");
                }
                finally { SetBusy(false); }
            });
        }
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace CatiaAICADCAM
{
    public class MainForm : Form
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private AppConfig _cfg;
        private PartProjectSpec _currentSpec = new PartProjectSpec();
        private string _imagePath = "";
        private string _lastAptPath = "";
        private string _lastError = "";

        // Top controls
        private ComboBox _cmbController;
        private ComboBox _cmbZZero;
        private TextBox _txtProgNum;
        private TextBox _txtOutDir;
        private Label _lblStatus;

        // Left controls
        private ComboBox _cmbPreset;
        private TabControl _leftTabs;
        private TextBox _txtPrompt;

        // Local Image / DXF tab controls
        private PictureBox _picOverlay;
        private Label _lblImgStatus;
        private TextBox _txtImgTargetLen;
        private TextBox _txtImgThick;
        private CheckBox _chkImgInvert;
        private TrackBar _trkThreshold;
        private Label _lblThreshVal;

        // Optional AI tab controls
        private ComboBox _cmbAiPreset;
        private TextBox _txtApiBase;
        private TextBox _txtApiKey;
        private TextBox _txtModel;
        private TextBox _txtVisionBase;
        private TextBox _txtVisionKey;
        private TextBox _txtVisionModel;

        // Execution buttons
        private Button _btnPartOnly;
        private Button _btnFullCadCam;
        private Button _btnGCodeOnly;
        private Button _btnLocalParse;
        private Button _btnExtractImg;
        private Button _btnAiGenerate;

        // Right controls
        private TabControl _rightTabs;
        private TextBox _txtPartName;
        private ComboBox _cmbMachineType;
        private TextBox _txtStockH;
        private ListView _lvFeatures;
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

            // Load default milling plate into feature builder right away so user can click "仅生成3D零件" immediately
            string defPreset = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "presets", "01_milling_plate.json");
            if (File.Exists(defPreset))
            {
                try
                {
                    var spec = JsonFormatter.DeserializeProject(File.ReadAllText(defPreset, Encoding.UTF8));
                    SetCurrentSpec(spec, false);
                }
                catch { }
            }
        }

        private void InitializeUi()
        {
            Text = "CatiaAICADCAM v2.0 — CATIA V5R20 离线建模·图片/DXF转3D·加工G代码工作台";
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            Size = new Size(1380, 860);
            MinimumSize = new Size(1160, 720);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Microsoft YaHei UI", 9F);
            AllowDrop = true;
            DragEnter += OnFormDragEnter;
            DragDrop += OnFormDragDrop;

            // === TOP BAR ===
            var topPanel = new Panel { Dock = DockStyle.Top, Height = 50, BackColor = Color.FromArgb(242, 245, 249), Padding = new Padding(8, 6, 8, 6) };
            int tx = 10;

            var btnConn = new Button { Text = "连接/启动 CATIA", Left = tx, Top = 10, Width = 122, Height = 30, BackColor = Color.FromArgb(30, 102, 200), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
            btnConn.Click += (s, e) => TestCatiaConnection();
            topPanel.Controls.Add(btnConn); tx += 130;

            topPanel.Controls.Add(new Label { Text = "数控系统:", Left = tx, Top = 16, Width = 62 }); tx += 64;
            _cmbController = new ComboBox { Left = tx, Top = 12, Width = 178, DropDownStyle = ComboBoxStyle.DropDownList };
            _cmbController.Items.AddRange(new object[] {
                "FANUC_MILL (法兰克3轴铣)",
                "GSK_MILL (广数/凯恩帝铣)",
                "FANUC_LATHE (法兰克车床)",
                "GSK_LATHE (广数/凯恩帝车)"
            });
            _cmbController.SelectedIndexChanged += (s, e) => SaveUiToConfig();
            topPanel.Controls.Add(_cmbController); tx += 186;

            topPanel.Controls.Add(new Label { Text = "Z0基准:", Left = tx, Top = 16, Width = 52 }); tx += 54;
            _cmbZZero = new ComboBox { Left = tx, Top = 12, Width = 122, DropDownStyle = ComboBoxStyle.DropDownList };
            _cmbZZero.Items.AddRange(new object[] { "top (顶面Z0)", "bottom (底面Z0)" });
            _cmbZZero.SelectedIndexChanged += (s, e) => SaveUiToConfig();
            topPanel.Controls.Add(_cmbZZero); tx += 130;

            topPanel.Controls.Add(new Label { Text = "程序号:", Left = tx, Top = 16, Width = 48 }); tx += 50;
            _txtProgNum = new TextBox { Left = tx, Top = 13, Width = 62, Text = "O0001" };
            topPanel.Controls.Add(_txtProgNum); tx += 70;

            topPanel.Controls.Add(new Label { Text = "输出目录:", Left = tx, Top = 16, Width = 62 }); tx += 64;
            _txtOutDir = new TextBox { Left = tx, Top = 13, Width = 240 };
            topPanel.Controls.Add(_txtOutDir); tx += 245;

            var btnBrowseOut = new Button { Text = "...", Left = tx, Top = 12, Width = 30, Height = 26 };
            btnBrowseOut.Click += (s, e) =>
            {
                using (var fbd = new FolderBrowserDialog { SelectedPath = _txtOutDir.Text })
                {
                    if (fbd.ShowDialog() == DialogResult.OK) { _txtOutDir.Text = fbd.SelectedPath; SaveUiToConfig(); }
                }
            };
            topPanel.Controls.Add(btnBrowseOut); tx += 36;

            var btnOpenOut = new Button { Text = "打开目录", Left = tx, Top = 12, Width = 76, Height = 26 };
            btnOpenOut.Click += (s, e) => { try { Directory.CreateDirectory(_txtOutDir.Text); Process.Start("explorer.exe", _txtOutDir.Text); } catch (Exception ex) { MessageBox.Show(ex.Message); } };
            topPanel.Controls.Add(btnOpenOut);

            // === STATUS BAR ===
            var statusPanel = new Panel { Dock = DockStyle.Bottom, Height = 28, BackColor = Color.FromArgb(235, 238, 243) };
            _lblStatus = new Label { Text = "就绪 | 纯本地离线可用（无需 AI / 无需 API Key）| 支持普通 3D 零件一键生成与可选加工 G 代码", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(10, 0, 0, 0) };
            statusPanel.Controls.Add(_lblStatus);

            // === MAIN SPLIT ===
            var split = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1, SplitterWidth = 6 };

            // === LEFT PANEL ===
            var leftRoot = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(248, 250, 252) };

            // Left Top: Preset bar
            var presetBar = new Panel { Dock = DockStyle.Top, Height = 40, Padding = new Padding(10, 8, 10, 4) };
            presetBar.Controls.Add(new Label { Text = "快速预设模板:", Left = 10, Top = 12, Width = 96, Font = new Font(Font, FontStyle.Bold) });
            _cmbPreset = new ComboBox { Left = 110, Top = 8, Width = 395, DropDownStyle = ComboBoxStyle.DropDownList };
            _cmbPreset.SelectedIndexChanged += OnPresetChanged;
            presetBar.Controls.Add(_cmbPreset);

            // Left Bottom: Dedicated Execution Buttons (ALWAYS visible!)
            var execDock = new Panel { Dock = DockStyle.Bottom, Height = 118, BackColor = Color.FromArgb(238, 242, 248), Padding = new Padding(10, 8, 10, 8) };
            _btnPartOnly = new Button
            {
                Text = "▶ 仅生成 3D 零件 (.CATPart)  [极速纯建模 · 不算刀路]",
                Left = 10, Top = 10, Width = 495, Height = 48,
                BackColor = Color.FromArgb(32, 148, 86), ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat, Font = new Font("Microsoft YaHei UI", 10.5F, FontStyle.Bold)
            };
            _btnPartOnly.Click += (s, e) => RunPipeline(true);
            execDock.Controls.Add(_btnPartOnly);

            _btnFullCadCam = new Button
            {
                Text = "⚙ 建模 + 生成加工工艺 + G 代码 (全套)",
                Left = 10, Top = 66, Width = 315, Height = 40,
                BackColor = Color.FromArgb(30, 108, 198), ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat, Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Bold)
            };
            _btnFullCadCam.Click += (s, e) => RunPipeline(false);
            execDock.Controls.Add(_btnFullCadCam);

            _btnGCodeOnly = new Button
            {
                Text = "📄 仅输出 G 代码",
                Left = 333, Top = 66, Width = 172, Height = 40,
                BackColor = Color.FromArgb(235, 165, 52), ForeColor = Color.Black,
                FlatStyle = FlatStyle.Flat, Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Bold)
            };
            _btnGCodeOnly.Click += OnRepostGCodeClick;
            execDock.Controls.Add(_btnGCodeOnly);

            // Left Middle: 3 Mode Tabs
            _leftTabs = new TabControl { Dock = DockStyle.Fill, Padding = new Point(10, 6) };

            // --- LEFT TAB 1: Local Offline Chinese Text Parser ---
            var ltText = new TabPage("1. 本地文字建模 (免Key)");
            var pText = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(10) };
            int ty = 10;
            pText.Controls.Add(new Label
            {
                Text = "输入中文零件描述（完全本地解析，无需 API Key，不联网也能秒出）：",
                Left = 10, Top = ty, Width = 475, Font = new Font(Font, FontStyle.Bold)
            });
            ty += 24;
            _txtPrompt = new TextBox
            {
                Left = 10, Top = ty, Width = 475, Height = 155, Multiline = true, ScrollBars = ScrollBars.Vertical,
                Font = new Font("Microsoft YaHei UI", 9.5F),
                Text = "做一个120x80x18的铝合金底板，中心铣一个60x40深8圆角R5的凹槽，四角打4个直径8通孔，孔距100x60。"
            };
            pText.Controls.Add(_txtPrompt);
            ty += 164;

            pText.Controls.Add(new Label { Text = "一键填入常用句式示例：", Left = 10, Top = ty + 4, Width = 160, ForeColor = Color.DimGray });
            ty += 24;
            AddSampleChip(pText, "安装板+型腔+4孔", 10, ty, 115,
                "做一个120x80x18的铝合金底板，中心铣一个60x40深8圆角R5的凹槽，四角打4个直径8通孔，孔距100x60。");
            AddSampleChip(pText, "圆盘法兰+6均布孔", 130, ty, 120,
                "外径100厚20的法兰盘，顶面凸台直径56高12，中心通孔直径28，圆周均布6个直径8.5通孔，分度圆78。");
            AddSampleChip(pText, "三阶梯车削轴", 255, ty, 108,
                "做一个阶梯轴：直径30长25，直径44长30，直径56长25，退刀槽宽4底径25，中心孔直径10深20。");
            AddSampleChip(pText, "键槽连接块", 368, ty, 115,
                "做一个100x60x20底板，中间加工腰形槽长40宽12深8，四角沉头孔直径6沉头11深5，边距12。");
            ty += 38;

            _btnLocalParse = new Button
            {
                Text = "⚡ 本地解析文字 → 生成特征方案 (0 Key · 毫秒出图)",
                Left = 10, Top = ty, Width = 475, Height = 42,
                BackColor = Color.FromArgb(45, 118, 210), ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat, Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold)
            };
            _btnLocalParse.Click += OnLocalTextParseClick;
            pText.Controls.Add(_btnLocalParse);
            ty += 52;

            pText.Controls.Add(new Label
            {
                Text = "支持识别的关键词：\r\n• 基体：120x80x18底板 / 外径100厚20法兰 / 阶梯轴 直径30长25...\r\n• 槽腔：凹槽/型腔 60x40深8 R5 / 中心孔Ø28 / 腰形槽/键槽 长40宽12深8\r\n• 孔系：四角4个M8通孔 孔距100x60 / 圆周均布6个Ø8.5 分度圆78 / 沉头孔\r\n• 解析完成后，可在右侧【特征积木】里直接可视化增删改任何尺寸！",
                Left = 10, Top = ty, Width = 475, Height = 120, ForeColor = Color.FromArgb(70, 80, 95)
            });
            ltText.Controls.Add(pText);

            // --- LEFT TAB 2: Local Offline Image / DXF to 3D ---
            var ltImg = new TabPage("2. 图片/DXF转3D (免Key)");
            var pImg = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(10) };
            int iy = 10;

            var btnPickImg = new Button { Text = "选择 2D 图片 (PNG/JPG/BMP)", Left = 10, Top = iy, Width = 230, Height = 32, BackColor = Color.FromArgb(45, 118, 210), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
            btnPickImg.Click += OnPickImage;
            pImg.Controls.Add(btnPickImg);

            var btnImportDxf = new Button { Text = "直接导入 .DXF 图纸 (1:1精准)", Left = 250, Top = iy, Width = 235, Height = 32, BackColor = Color.FromArgb(32, 148, 86), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
            btnImportDxf.Click += OnImportDxfClick;
            pImg.Controls.Add(btnImportDxf);
            iy += 40;

            _picOverlay = new PictureBox { Left = 10, Top = iy, Width = 475, Height = 230, BorderStyle = BorderStyle.FixedSingle, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.White };
            pImg.Controls.Add(_picOverlay);
            iy += 236;

            _lblImgStatus = new Label { Text = "支持直接拖拽图片或 .DXF 文件到本窗口（绿线=外轮廓，红圈=识别到的圆孔，橙线=异形内孔）", Left = 10, Top = iy, Width = 475, Height = 34, ForeColor = Color.SteelBlue };
            pImg.Controls.Add(_lblImgStatus);
            iy += 38;

            pImg.Controls.Add(new Label { Text = "外轮廓总长(mm):", Left = 10, Top = iy + 3, Width = 106 });
            _txtImgTargetLen = new TextBox { Left = 118, Top = iy, Width = 72, Text = "120" };
            pImg.Controls.Add(_txtImgTargetLen);

            pImg.Controls.Add(new Label { Text = "拉伸厚度(mm):", Left = 202, Top = iy + 3, Width = 96 });
            _txtImgThick = new TextBox { Left = 300, Top = iy, Width = 72, Text = "15" };
            pImg.Controls.Add(_txtImgThick);

            _chkImgInvert = new CheckBox { Text = "反相(黑底白图)", Left = 380, Top = iy + 2, Width = 115 };
            pImg.Controls.Add(_chkImgInvert);
            iy += 32;

            pImg.Controls.Add(new Label { Text = "二值阈值(0=自动):", Left = 10, Top = iy + 4, Width = 118 });
            _trkThreshold = new TrackBar { Left = 130, Top = iy, Width = 290, Minimum = 0, Maximum = 250, Value = 0, TickFrequency = 25, AutoSize = false, Height = 26 };
            _lblThreshVal = new Label { Text = "自动", Left = 428, Top = iy + 4, Width = 55 };
            _trkThreshold.Scroll += (s, e) => { _lblThreshVal.Text = _trkThreshold.Value == 0 ? "自动" : _trkThreshold.Value.ToString(); };
            pImg.Controls.Add(_trkThreshold);
            pImg.Controls.Add(_lblThreshVal);
            iy += 36;

            _btnExtractImg = new Button
            {
                Text = "🔍 本地离线提取轮廓与圆孔 → 生成 3D 方案 (0 Key)",
                Left = 10, Top = iy, Width = 475, Height = 40,
                BackColor = Color.FromArgb(108, 74, 194), ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat, Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold)
            };
            _btnExtractImg.Click += OnExtractImageClick;
            pImg.Controls.Add(_btnExtractImg);
            ltImg.Controls.Add(pImg);

            // --- LEFT TAB 3: Optional AI Helper ---
            var ltAi = new TabPage("3. AI 助手 (可选)");
            var pAi = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(10) };
            int ay = 10;

            pAi.Controls.Add(new Label { Text = "遇到复杂斜拍实物图或自由长描述时，可使用本页可选 AI 辅助（平时完全无需打开）：", Left = 10, Top = ay, Width = 475, Height = 32, ForeColor = Color.DimGray });
            ay += 36;

            var btnCopyPrompt = new Button { Text = "免Key模式：一键复制工程提示词（发给网页版AI）", Left = 10, Top = ay, Width = 310, Height = 36, BackColor = Color.FromArgb(240, 173, 78), FlatStyle = FlatStyle.Flat, Font = new Font(Font, FontStyle.Bold) };
            btnCopyPrompt.Click += OnCopyKeylessPrompt;
            pAi.Controls.Add(btnCopyPrompt);

            var btnPasteJson = new Button { Text = "粘贴导入AI方案", Left = 328, Top = ay, Width = 157, Height = 36, BackColor = Color.FromArgb(230, 236, 245), FlatStyle = FlatStyle.Flat };
            btnPasteJson.Click += OnPasteJsonFromClipboard;
            pAi.Controls.Add(btnPasteJson);
            ay += 46;

            var grpApi = new GroupBox { Text = "API 接口配置（可选：DeepSeek + 视觉兼容接口）", Left = 10, Top = ay, Width = 475, Height = 232 };
            int gy = 24;
            grpApi.Controls.Add(new Label { Text = "接口预设:", Left = 10, Top = gy + 3, Width = 72 });
            _cmbAiPreset = new ComboBox { Left = 84, Top = gy, Width = 220, DropDownStyle = ComboBoxStyle.DropDownList };
            _cmbAiPreset.Items.AddRange(new object[] { "DeepSeek", "通义千问 (DashScope)", "硅基流动 (SiliconFlow)", "自定义 OpenAI 兼容" });
            _cmbAiPreset.SelectedIndexChanged += OnAiPresetChanged;
            grpApi.Controls.Add(_cmbAiPreset);

            var btnSaveCfg = new Button { Text = "保存配置", Left = 376, Top = gy - 1, Width = 86, Height = 26 };
            btnSaveCfg.Click += (s, e) => { SaveUiToConfig(); AppendLog("配置已保存到 config.json。"); };
            grpApi.Controls.Add(btnSaveCfg);
            gy += 30;

            grpApi.Controls.Add(new Label { Text = "Base URL:", Left = 10, Top = gy + 3, Width = 72 });
            _txtApiBase = new TextBox { Left = 84, Top = gy, Width = 378 };
            grpApi.Controls.Add(_txtApiBase); gy += 28;

            grpApi.Controls.Add(new Label { Text = "模型名称:", Left = 10, Top = gy + 3, Width = 72 });
            _txtModel = new TextBox { Left = 84, Top = gy, Width = 148 };
            grpApi.Controls.Add(_txtModel);
            grpApi.Controls.Add(new Label { Text = "API Key:", Left = 240, Top = gy + 3, Width = 58 });
            _txtApiKey = new TextBox { Left = 300, Top = gy, Width = 162, UseSystemPasswordChar = true };
            grpApi.Controls.Add(_txtApiKey); gy += 32;

            grpApi.Controls.Add(new Label { Text = "── 视觉识图接口（仅当传图且主接口为 DeepSeek 时自动切换）──", Left = 10, Top = gy, Width = 452, ForeColor = Color.SteelBlue });
            gy += 22;

            grpApi.Controls.Add(new Label { Text = "视觉URL:", Left = 10, Top = gy + 3, Width = 72 });
            _txtVisionBase = new TextBox { Left = 84, Top = gy, Width = 378 };
            grpApi.Controls.Add(_txtVisionBase); gy += 28;

            grpApi.Controls.Add(new Label { Text = "视觉模型:", Left = 10, Top = gy + 3, Width = 72 });
            _txtVisionModel = new TextBox { Left = 84, Top = gy, Width = 148 };
            grpApi.Controls.Add(_txtVisionModel);
            grpApi.Controls.Add(new Label { Text = "视觉Key:", Left = 240, Top = gy + 3, Width = 58 });
            _txtVisionKey = new TextBox { Left = 300, Top = gy, Width = 162, UseSystemPasswordChar = true };
            grpApi.Controls.Add(_txtVisionKey);
            pAi.Controls.Add(grpApi);
            ay += 242;

            _btnAiGenerate = new Button { Text = "调用 AI API 生成工程方案", Left = 10, Top = ay, Width = 260, Height = 36, BackColor = Color.FromArgb(45, 118, 210), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
            _btnAiGenerate.Click += OnAiGenerateClick;
            pAi.Controls.Add(_btnAiGenerate);

            var btnRepair = new Button { Text = "报错自动修复 / 复制纠错词", Left = 278, Top = ay, Width = 207, Height = 36, BackColor = Color.FromArgb(248, 236, 236), ForeColor = Color.DarkRed, FlatStyle = FlatStyle.Flat };
            btnRepair.Click += OnRepairClick;
            pAi.Controls.Add(btnRepair);
            ltAi.Controls.Add(pAi);

            _leftTabs.TabPages.AddRange(new TabPage[] { ltText, ltImg, ltAi });

            leftRoot.Controls.Add(_leftTabs);
            leftRoot.Controls.Add(presetBar);
            leftRoot.Controls.Add(execDock);
            split.Panel1.Controls.Add(leftRoot);

            // === RIGHT PANEL (5 TABS) ===
            _rightTabs = new TabControl { Dock = DockStyle.Fill };

            // Right Tab 1: Visual Feature Builder (NO JSON required!)
            var rtBuilder = new TabPage("特征积木 (可视化搭零件)");
            var bTop = new Panel { Dock = DockStyle.Top, Height = 108, BackColor = Color.FromArgb(246, 248, 252), Padding = new Padding(8) };

            bTop.Controls.Add(new Label { Text = "零件名:", Left = 8, Top = 12, Width = 50 });
            _txtPartName = new TextBox { Left = 60, Top = 9, Width = 165, Text = "MyPart" };
            _txtPartName.TextChanged += (s, e) => { _currentSpec.part_name = _txtPartName.Text.Trim(); SyncSpecToJsonBox(); };
            bTop.Controls.Add(_txtPartName);

            bTop.Controls.Add(new Label { Text = "类型:", Left = 235, Top = 12, Width = 38 });
            _cmbMachineType = new ComboBox { Left = 275, Top = 9, Width = 120, DropDownStyle = ComboBoxStyle.DropDownList };
            _cmbMachineType.Items.AddRange(new object[] { "mill_3axis", "lathe_2axis" });
            _cmbMachineType.SelectedIndexChanged += (s, e) => { if (_cmbMachineType.SelectedItem != null) { _currentSpec.machine_type = _cmbMachineType.SelectedItem.ToString(); SyncSpecToJsonBox(); } };
            bTop.Controls.Add(_cmbMachineType);

            bTop.Controls.Add(new Label { Text = "总高/基准Ztop:", Left = 406, Top = 12, Width = 96 });
            _txtStockH = new TextBox { Left = 504, Top = 9, Width = 58, Text = "20" };
            _txtStockH.TextChanged += (s, e) =>
            {
                double v;
                if (double.TryParse(_txtStockH.Text, NumberStyles.Float, Inv, out v) && v >= 0)
                {
                    _currentSpec.stock.height = v; _currentSpec.stock.z_top = v; _currentSpec.stock.z_safe = v + 30;
                    SyncSpecToJsonBox();
                }
            };
            bTop.Controls.Add(_txtStockH);

            // Feature Add Buttons Row 1 & Row 2
            int bx = 8;
            AddFeatBtn(bTop, "+矩形凸台", bx, 40, 82, "pad_rect"); bx += 86;
            AddFeatBtn(bTop, "+圆柱凸台", bx, 40, 82, "pad_circle"); bx += 86;
            AddFeatBtn(bTop, "+矩形型腔", bx, 40, 82, "pocket_rect"); bx += 86;
            AddFeatBtn(bTop, "+圆形凹槽", bx, 40, 82, "pocket_circle"); bx += 86;
            AddFeatBtn(bTop, "+腰形/键槽", bx, 40, 86, "pocket_slot"); bx += 90;
            AddFeatBtn(bTop, "+单孔/沉头", bx, 40, 86, "hole"); bx += 90;
            AddFeatBtn(bTop, "+圆周阵列孔", bx, 40, 92, "hole_pattern_circular"); bx += 96;
            AddFeatBtn(bTop, "+矩形阵列孔", bx, 40, 92, "hole_pattern_rect");

            int bx2 = 8;
            AddFeatBtn(bTop, "+车削阶梯轴", bx2, 72, 92, "shaft_revolve"); bx2 += 96;
            AddFeatBtn(bTop, "+车削退刀槽", bx2, 72, 92, "groove_revolve"); bx2 += 96;
            AddFeatBtn(bTop, "+多边形凸台", bx2, 72, 92, "pad_polygon"); bx2 += 106;

            var btnEditF = new Button { Text = "编辑选中", Left = bx2, Top = 72, Width = 78, Height = 26, BackColor = Color.FromArgb(230, 240, 255), FlatStyle = FlatStyle.Flat };
            btnEditF.Click += (s, e) => EditSelectedFeature();
            bTop.Controls.Add(btnEditF); bx2 += 82;

            var btnUpF = new Button { Text = "上移", Left = bx2, Top = 72, Width = 50, Height = 26 };
            btnUpF.Click += (s, e) => MoveSelectedFeature(-1);
            bTop.Controls.Add(btnUpF); bx2 += 54;

            var btnDnF = new Button { Text = "下移", Left = bx2, Top = 72, Width = 50, Height = 26 };
            btnDnF.Click += (s, e) => MoveSelectedFeature(1);
            bTop.Controls.Add(btnDnF); bx2 += 54;

            var btnDelF = new Button { Text = "删除", Left = bx2, Top = 72, Width = 56, Height = 26, ForeColor = Color.DarkRed };
            btnDelF.Click += (s, e) => DeleteSelectedFeature();
            bTop.Controls.Add(btnDelF); bx2 += 60;

            var btnClrF = new Button { Text = "清空", Left = bx2, Top = 72, Width = 56, Height = 26 };
            btnClrF.Click += (s, e) => { _currentSpec.features.Clear(); _currentSpec.machining.Clear(); RefreshFeatureList(); SyncSpecToJsonBox(); };
            bTop.Controls.Add(btnClrF);

            _lvFeatures = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, GridLines = true, Font = new Font("Microsoft YaHei UI", 9.5F) };
            _lvFeatures.Columns.Add("#", 40);
            _lvFeatures.Columns.Add("特征名称", 150);
            _lvFeatures.Columns.Add("类型", 130);
            _lvFeatures.Columns.Add("关键几何参数（双击任意行可直接修改）", 450);
            _lvFeatures.DoubleClick += (s, e) => EditSelectedFeature();

            rtBuilder.Controls.Add(_lvFeatures);
            rtBuilder.Controls.Add(bTop);

            // Right Tab 2: JSON Plan
            var rtJson = new TabPage("工程方案 (JSON)");
            var jsonBar = new Panel { Dock = DockStyle.Top, Height = 34, Padding = new Padding(6, 4, 6, 4) };
            var btnApplyJson = new Button { Text = "从 JSON 同步到特征积木", Left = 6, Top = 4, Width = 172, Height = 26, BackColor = Color.FromArgb(232, 244, 255) };
            btnApplyJson.Click += (s, e) =>
            {
                try { SetCurrentSpec(JsonFormatter.DeserializeProject(_txtJson.Text), true); _rightTabs.SelectedIndex = 0; }
                catch (Exception ex) { MessageBox.Show("JSON 格式错误: " + ex.Message); }
            };
            var btnFmtJson = new Button { Text = "格式化", Left = 184, Top = 4, Width = 72, Height = 26 };
            btnFmtJson.Click += (s, e) => { try { _txtJson.Text = JsonFormatter.Format(JsonFormatter.ExtractJsonBlock(_txtJson.Text)); } catch { } };
            var btnSaveJson = new Button { Text = "保存方案...", Left = 262, Top = 4, Width = 86, Height = 26 };
            btnSaveJson.Click += (s, e) => { using (var sfd = new SaveFileDialog { Filter = "JSON|*.json", FileName = _currentSpec.part_name + ".json" }) { if (sfd.ShowDialog() == DialogResult.OK) File.WriteAllText(sfd.FileName, _txtJson.Text, Encoding.UTF8); } };
            var btnLoadJson = new Button { Text = "打开方案...", Left = 354, Top = 4, Width = 86, Height = 26 };
            btnLoadJson.Click += (s, e) => { using (var ofd = new OpenFileDialog { Filter = "JSON|*.json" }) { if (ofd.ShowDialog() == DialogResult.OK) { SetCurrentSpec(JsonFormatter.DeserializeProject(File.ReadAllText(ofd.FileName, Encoding.UTF8)), true); } } };
            jsonBar.Controls.AddRange(new Control[] { btnApplyJson, btnFmtJson, btnSaveJson, btnLoadJson });
            _txtJson = new TextBox { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Both, WordWrap = false, Font = new Font("Consolas", 9.5F) };
            rtJson.Controls.Add(_txtJson);
            rtJson.Controls.Add(jsonBar);

            // Right Tab 3: G-Code Preview
            var rtGCode = new TabPage("G 代码预览 (.nc)");
            var gcBar = new Panel { Dock = DockStyle.Top, Height = 34, Padding = new Padding(6, 4, 6, 4) };
            var btnCopyGc = new Button { Text = "复制 G 代码", Left = 6, Top = 4, Width = 96, Height = 26 };
            btnCopyGc.Click += (s, e) => { if (!string.IsNullOrEmpty(_txtGCode.Text)) { Clipboard.SetText(_txtGCode.Text); SetStatus("G 代码已复制到剪贴板。"); } };
            var btnSaveGc = new Button { Text = "另存为 .nc...", Left = 108, Top = 4, Width = 100, Height = 26 };
            btnSaveGc.Click += (s, e) => { using (var sfd = new SaveFileDialog { Filter = "NC G代码|*.nc;*.tap;*.txt", FileName = _currentSpec.part_name + ".nc" }) { if (sfd.ShowDialog() == DialogResult.OK) File.WriteAllText(sfd.FileName, _txtGCode.Text, Encoding.ASCII); } };
            var btnRepost = new Button { Text = "按当前系统/Z0基准重新后处理", Left = 214, Top = 4, Width = 215, Height = 26, BackColor = Color.FromArgb(232, 244, 255) };
            btnRepost.Click += OnRepostGCodeClick;
            gcBar.Controls.AddRange(new Control[] { btnCopyGc, btnSaveGc, btnRepost });
            _txtGCode = new TextBox { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Both, WordWrap = false, Font = new Font("Consolas", 10F), BackColor = Color.FromArgb(25, 28, 34), ForeColor = Color.FromArgb(220, 240, 220) };
            rtGCode.Controls.Add(_txtGCode);
            rtGCode.Controls.Add(gcBar);

            // Right Tab 4: Execution Log
            var rtLog = new TabPage("执行日志");
            _txtLog = new TextBox { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Both, ReadOnly = true, Font = new Font("Consolas", 9.5F) };
            rtLog.Controls.Add(_txtLog);

            // Right Tab 5: CATScript Source
            var rtScript = new TabPage("CATScript 宏源码");
            var scBar = new Panel { Dock = DockStyle.Top, Height = 34, Padding = new Padding(6, 4, 6, 4) };
            var btnCopySc = new Button { Text = "复制宏源码", Left = 6, Top = 4, Width = 96, Height = 26 };
            btnCopySc.Click += (s, e) => { if (!string.IsNullOrEmpty(_txtCatScript.Text)) Clipboard.SetText(_txtCatScript.Text); };
            scBar.Controls.Add(btnCopySc);
            _txtCatScript = new TextBox { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Both, WordWrap = false, Font = new Font("Consolas", 9.5F) };
            rtScript.Controls.Add(_txtCatScript);
            rtScript.Controls.Add(scBar);

            _rightTabs.TabPages.AddRange(new TabPage[] { rtBuilder, rtJson, rtGCode, rtLog, rtScript });
            split.Panel2.Controls.Add(_rightTabs);

            Controls.Add(split);
            Controls.Add(topPanel);
            Controls.Add(statusPanel);

            Load += (s, e) =>
            {
                try
                {
                    split.Panel1MinSize = 510;
                    split.Panel2MinSize = 460;
                    if (split.Width > 1000) split.SplitterDistance = 525;
                }
                catch { }
            };
        }

        private void AddSampleChip(Panel p, string label, int x, int y, int w, string text)
        {
            var btn = new Button { Text = label, Left = x, Top = y, Width = w, Height = 28, BackColor = Color.FromArgb(234, 240, 248), FlatStyle = FlatStyle.Flat };
            btn.Click += (s, e) => { _txtPrompt.Text = text; };
            p.Controls.Add(btn);
        }

        private void AddFeatBtn(Panel p, string label, int x, int y, int w, string featType)
        {
            var btn = new Button { Text = label, Left = x, Top = y, Width = w, Height = 26, BackColor = Color.White, FlatStyle = FlatStyle.Flat };
            btn.Click += (s, e) => AddNewFeatureInteractive(featType);
            p.Controls.Add(btn);
        }

        private string TranslateFeatureType(string t)
        {
            switch ((t ?? "").ToLowerInvariant())
            {
                case "pad_rect": return "矩形凸台";
                case "pad_circle": return "圆柱凸台";
                case "pad_polygon": return "多边形凸台";
                case "pocket_rect": return "矩形型腔";
                case "pocket_circle": return "圆形凹槽/孔";
                case "pocket_slot": return "腰形/键槽";
                case "pocket_polygon": return "异形内孔/槽";
                case "hole": return "单孔/沉头孔";
                case "hole_pattern_circular": return "圆周阵列孔";
                case "hole_pattern_rect": return "矩形阵列孔";
                case "shaft_revolve": return "回转阶梯轴";
                case "groove_revolve": return "回转退刀槽";
                default: return t;
            }
        }

        private string DescribeFeature(CadFeatureSpec f)
        {
            string t = (f.type ?? "").ToLowerInvariant();
            if (t == "pad_rect") return string.Format(Inv, "中心({0:0.#},{1:0.#}) 尺寸 {2:0.#}×{3:0.#} H={4:0.#} Z起={5:0.#} R={6:0.#}", f.cx, f.cy, f.length, f.width, f.height, f.z_start, f.corner_radius);
            if (t == "pad_circle") return string.Format(Inv, "圆心({0:0.#},{1:0.#}) Ø{2:0.#} H={3:0.#} Z起={4:0.#}", f.cx, f.cy, f.diameter, f.height, f.z_start);
            if (t == "pocket_rect") return string.Format(Inv, "中心({0:0.#},{1:0.#}) 尺寸 {2:0.#}×{3:0.#} 深={4:0.#} R={5:0.#} Z顶={6:0.#}", f.cx, f.cy, f.length, f.width, f.depth, f.corner_radius, f.z_top);
            if (t == "pocket_circle") return string.Format(Inv, "圆心({0:0.#},{1:0.#}) Ø{2:0.#} 深={3:0.#} Z顶={4:0.#}", f.cx, f.cy, f.diameter, f.depth, f.z_top);
            if (t == "pocket_slot") return string.Format(Inv, "({0:0.#},{1:0.#})→({2:0.#},{3:0.#}) 宽={4:0.#} 深={5:0.#}", f.x1, f.y1, f.x2, f.y2, f.width, f.depth);
            if (t == "hole") return string.Format(Inv, "({0:0.#},{1:0.#}) Ø{2:0.#} {3} ({4})", f.x, f.y, f.diameter, f.through ? "通孔" : ("深" + f.depth), f.hole_type);
            if (t == "hole_pattern_circular") return string.Format(Inv, "{0}个 Ø{1:0.#} PCD={2:0.#} {3}", f.count, f.diameter, f.pcd, f.through ? "通孔" : ("深" + f.depth));
            if (t == "hole_pattern_rect") return string.Format(Inv, "{0}×{1} Ø{2:0.#} 间距 {3:0.#}×{4:0.#} {5}", f.nx, f.ny, f.diameter, f.dx, f.dy, f.through ? "通孔" : ("深" + f.depth));
            if (t == "shaft_revolve" || t == "groove_revolve") return string.Format(Inv, "轮廓点 {0} 个（Z, 半径R）", f.profile != null ? f.profile.Count : 0);
            if (t == "pad_polygon") return string.Format(Inv, "外轮廓 {0} 顶点 拉伸H={1:0.#}", f.points != null ? f.points.Count : 0, f.height);
            if (t == "pocket_polygon") return string.Format(Inv, "内轮廓 {0} 顶点 切深D={1:0.#}", f.points != null ? f.points.Count : 0, f.depth);
            return "";
        }

        private void SetCurrentSpec(PartProjectSpec spec, bool switchToBuilder)
        {
            _currentSpec = spec ?? new PartProjectSpec();
            _txtPartName.Text = _currentSpec.part_name ?? "Part1";
            _cmbMachineType.SelectedIndex = (_currentSpec.machine_type == "lathe_2axis") ? 1 : 0;
            _txtStockH.Text = (_currentSpec.stock.z_top > 0 ? _currentSpec.stock.z_top : _currentSpec.stock.height).ToString("0.###", Inv);
            if (_currentSpec.machine_type == "lathe_2axis")
                _cmbController.SelectedIndex = SelectedControllerCode().StartsWith("GSK") ? 3 : 2;
            else
                _cmbController.SelectedIndex = SelectedControllerCode().StartsWith("GSK") ? 1 : 0;

            RefreshFeatureList();
            SyncSpecToJsonBox();
            if (switchToBuilder) _rightTabs.SelectedIndex = 0;
        }

        private void RefreshFeatureList()
        {
            _lvFeatures.BeginUpdate();
            _lvFeatures.Items.Clear();
            for (int i = 0; i < _currentSpec.features.Count; i++)
            {
                var f = _currentSpec.features[i];
                var item = new ListViewItem((i + 1).ToString());
                item.SubItems.Add(f.name ?? "");
                item.SubItems.Add(TranslateFeatureType(f.type));
                item.SubItems.Add(DescribeFeature(f));
                _lvFeatures.Items.Add(item);
            }
            _lvFeatures.EndUpdate();
        }

        private void SyncSpecToJsonBox()
        {
            try
            {
                var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                _txtJson.Text = JsonFormatter.Format(js.Serialize(_currentSpec));
            }
            catch { }
        }

        private void AddNewFeatureInteractive(string featType)
        {
            double zTop = _currentSpec.stock.z_top > 0 ? _currentSpec.stock.z_top : 20.0;
            var f = new CadFeatureSpec
            {
                type = featType,
                name = featType + "_" + (_currentSpec.features.Count + 1),
                z_start = 0, z_top = zTop, length = 80, width = 60, height = 20, depth = 8,
                diameter = 20, corner_radius = 5, through = true, pcd = 70, count = 6,
                x0 = -30, y0 = -20, nx = 2, ny = 2, dx = 60, dy = 40, x1 = -15, x2 = 15
            };
            if (featType == "shaft_revolve")
            {
                f.profile = new List<List<double>>
                {
                    new List<double> { 0, 0 }, new List<double> { 0, 15 }, new List<double> { -30, 15 },
                    new List<double> { -30, 25 }, new List<double> { -60, 25 }, new List<double> { -60, 0 }
                };
            }
            else if (featType == "groove_revolve")
            {
                f.profile = new List<List<double>>
                {
                    new List<double> { -26, 15 }, new List<double> { -30, 15 },
                    new List<double> { -30, 12.5 }, new List<double> { -26, 12.5 }
                };
            }
            else if (featType == "pad_polygon")
            {
                f.points = new List<List<double>>
                {
                    new List<double> { -40, -30 }, new List<double> { 40, -30 },
                    new List<double> { 40, 10 }, new List<double> { 10, 30 }, new List<double> { -40, 30 }
                };
            }

            using (var dlg = new FeatureEditorDialog(f, "新增特征 — " + TranslateFeatureType(featType)))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    _currentSpec.features.Add(dlg.Feature);
                    if (featType == "pad_rect" || featType == "pad_circle" || featType == "pad_polygon")
                    {
                        double newTop = dlg.Feature.z_start + dlg.Feature.height;
                        if (newTop > _currentSpec.stock.z_top)
                        {
                            _currentSpec.stock.z_top = newTop;
                            _currentSpec.stock.height = newTop;
                            _txtStockH.Text = newTop.ToString("0.###", Inv);
                        }
                    }
                    RefreshFeatureList();
                    SyncSpecToJsonBox();
                }
            }
        }

        private void EditSelectedFeature()
        {
            if (_lvFeatures.SelectedIndices.Count == 0) return;
            int idx = _lvFeatures.SelectedIndices[0];
            var f = _currentSpec.features[idx];
            using (var dlg = new FeatureEditorDialog(f, "编辑特征 — " + TranslateFeatureType(f.type)))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    RefreshFeatureList();
                    SyncSpecToJsonBox();
                }
            }
        }

        private void MoveSelectedFeature(int delta)
        {
            if (_lvFeatures.SelectedIndices.Count == 0) return;
            int idx = _lvFeatures.SelectedIndices[0];
            int next = idx + delta;
            if (next < 0 || next >= _currentSpec.features.Count) return;
            var tmp = _currentSpec.features[idx];
            _currentSpec.features[idx] = _currentSpec.features[next];
            _currentSpec.features[next] = tmp;
            RefreshFeatureList();
            _lvFeatures.Items[next].Selected = true;
            SyncSpecToJsonBox();
        }

        private void DeleteSelectedFeature()
        {
            if (_lvFeatures.SelectedIndices.Count == 0) return;
            int idx = _lvFeatures.SelectedIndices[0];
            _currentSpec.features.RemoveAt(idx);
            RefreshFeatureList();
            SyncSpecToJsonBox();
        }

        // === LOCAL OFFLINE TEXT PARSE ===
        private void OnLocalTextParseClick(object sender, EventArgs e)
        {
            try
            {
                string summary;
                var spec = LocalTextParser.ParseChineseDescription(_txtPrompt.Text, out summary);
                SetCurrentSpec(spec, true);
                AppendLog(summary);
                SetStatus(summary + " 可直接点【仅生成 3D 零件】！");
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "本地解析提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        // === LOCAL OFFLINE IMAGE EXTRACT ===
        private void OnExtractImageClick(object sender, EventArgs e)
        {
            try
            {
                double targetLen = 120, thick = 15;
                double.TryParse(_txtImgTargetLen.Text, NumberStyles.Float, Inv, out targetLen);
                double.TryParse(_txtImgThick.Text, NumberStyles.Float, Inv, out thick);
                if (targetLen < 2) targetLen = 100;
                if (thick < 0.5) thick = 10;

                var res = LocalImageAndDxfEngine.ExtractPartFromImage(_imagePath, targetLen, thick, _chkImgInvert.Checked, _trkThreshold.Value);
                if (_picOverlay.Image != null) _picOverlay.Image.Dispose();
                _picOverlay.Image = res.PreviewOverlay;
                _lblImgStatus.Text = res.Summary;
                SetCurrentSpec(res.Spec, true);
                AppendLog(res.Summary);
                SetStatus(res.Summary + " 直接点绿色按钮生成 CATIA 3D 零件！");
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "本地图片提取提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        // === LOCAL OFFLINE DXF IMPORT ===
        private void OnImportDxfClick(object sender, EventArgs e)
        {
            using (var ofd = new OpenFileDialog { Filter = "AutoCAD DXF 图纸|*.dxf|所有文件|*.*" })
            {
                if (ofd.ShowDialog() != DialogResult.OK) return;
                ImportDxfFile(ofd.FileName);
            }
        }

        private void ImportDxfFile(string path)
        {
            try
            {
                double thick = 15;
                double.TryParse(_txtImgThick.Text, NumberStyles.Float, Inv, out thick);
                if (thick < 0.5) thick = 10;
                string summary;
                var spec = LocalImageAndDxfEngine.ImportDxfToPart(path, thick, out summary);
                SetCurrentSpec(spec, true);
                _lblImgStatus.Text = summary;
                AppendLog(summary);
                SetStatus(summary + " 可直接点【仅生成 3D 零件】！");
            }
            catch (Exception ex)
            {
                MessageBox.Show("DXF 导入失败: " + ex.Message, "DXF 错误", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void OnPickImage(object sender, EventArgs e)
        {
            using (var ofd = new OpenFileDialog { Filter = "图片文件|*.png;*.jpg;*.jpeg;*.bmp" })
            {
                if (ofd.ShowDialog() == DialogResult.OK) LoadImageFile(ofd.FileName);
            }
        }

        private void LoadImageFile(string path)
        {
            try
            {
                _imagePath = path;
                if (_picOverlay.Image != null) _picOverlay.Image.Dispose();
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read))
                    _picOverlay.Image = Image.FromStream(fs);
                _lblImgStatus.Text = "已加载: " + Path.GetFileName(path) + " — 点击下方紫色按钮即可离线提取轮廓与圆孔！";
                _leftTabs.SelectedIndex = 1;
            }
            catch (Exception ex) { MessageBox.Show("加载图片失败: " + ex.Message); }
        }

        private void OnFormDragEnter(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy;
        }

        private void OnFormDragDrop(object sender, DragEventArgs e)
        {
            var files = (string[])e.Data.GetData(DataFormats.FileDrop);
            if (files == null || files.Length == 0) return;
            string f = files[0];
            string ext = Path.GetExtension(f).ToLowerInvariant();
            if (ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".bmp") LoadImageFile(f);
            else if (ext == ".dxf") { _leftTabs.SelectedIndex = 1; ImportDxfFile(f); }
            else if (ext == ".json") { SetCurrentSpec(JsonFormatter.DeserializeProject(File.ReadAllText(f, Encoding.UTF8)), true); }
        }

        // === EXECUTION (PART-ONLY vs FULL CAD+CAM) ===
        private void RunPipeline(bool partOnly)
        {
            SaveUiToConfig();
            PartProjectSpec spec;
            try
            {
                spec = JsonFormatter.DeserializeProject(_txtJson.Text);
            }
            catch (Exception ex)
            {
                MessageBox.Show("当前工程方案 JSON 有误：\r\n" + ex.Message, "方案错误", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            partOnly = partOnly || !PipelineRunner.CanMachine(spec);
            if (spec.surface_workflow == null && spec.wing_surface == null && (spec.features == null || spec.features.Count == 0))
            {
                MessageBox.Show("当前还没有任何 3D 特征！\r\n请先在左侧输入文字点【本地解析】、导入图片/DXF、选择预设或在右侧【特征积木】添加特征。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            string outDir = string.IsNullOrWhiteSpace(_cfg.OutputDir) ? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "output") : _cfg.OutputDir;
            Directory.CreateDirectory(outDir);

            SetBusy(true);
            _rightTabs.SelectedIndex = 3; // Log tab
            _lastError = "";
            SetStatus(partOnly ? "正在 CATIA V5R20 中极速生成 3D 零件（纯建模模式）..." : "正在 CATIA V5R20 中生成 3D 零件 + 加工工艺 + G 代码...");

            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    var res = PipelineRunner.ExecuteProject(spec, _cfg, outDir, partOnly, AppendLog);
                    _currentSpec = spec;
                    _lastAptPath = res.AptPath;

                    BeginInvoke(new Action(() =>
                    {
                        _txtCatScript.Text = res.CatScriptContent ?? "";
                        if (res.SurfaceAreaM2.HasValue)
                        {
                            SetStatus(string.Format(Inv, "已生成曲面 · 面积 {0:0.000000} m² · {1}", res.SurfaceAreaM2.Value, Path.GetFileName(res.PartPath)));
                        }
                        else if (!partOnly)
                        {
                            _txtGCode.Text = res.GCodeContent;
                            _rightTabs.SelectedIndex = 2; // G-Code tab
                            SetStatus(string.Format(Inv, "建模+加工完成！实体体积 {0:0.00} mm³ | G代码: {1}", res.MeasuredVolumeMm3, Path.GetFileName(res.GCodePath)));
                        }
                        else
                        {
                            SetStatus(string.Format(Inv, "3D 零件生成完成！特征数 {0} | 实体体积 {1:0.00} mm³ | 文件: {2}", res.CreatedFeatureCount, res.MeasuredVolumeMm3, Path.GetFileName(res.PartPath)));
                        }
                    }));
                }
                catch (Exception ex)
                {
                    _lastError = ex.Message;
                    AppendLog("执行出错: " + ex.ToString());
                    SetStatus("CATIA 执行出错，请查看日志。");
                    BeginInvoke(new Action(() => MessageBox.Show("CATIA 执行失败：\r\n" + ex.Message, "执行失败", MessageBoxButtons.OK, MessageBoxIcon.Error)));
                }
                finally { SetBusy(false); }
            });
        }

        private void OnRepostGCodeClick(object sender, EventArgs e)
        {
            SaveUiToConfig();
            try
            {
                var spec = JsonFormatter.DeserializeProject(_txtJson.Text);
                string ctrl = _cfg.Controller;
                bool isLathe = (spec.machine_type ?? "").Equals("lathe_2axis", StringComparison.OrdinalIgnoreCase);
                if (isLathe && !ctrl.EndsWith("_LATHE")) ctrl = ctrl.StartsWith("GSK") ? "GSK_LATHE" : "FANUC_LATHE";
                else if (!isLathe && ctrl.EndsWith("_LATHE")) ctrl = ctrl.StartsWith("GSK") ? "GSK_MILL" : "FANUC_MILL";

                string gcode = GCodePostProcessor.GenerateGCode(spec, _lastAptPath, ctrl, _cfg.ZZeroMode, _cfg.ProgramNumber);
                _txtGCode.Text = gcode;
                _rightTabs.SelectedIndex = 2;
                string outDir = string.IsNullOrWhiteSpace(_cfg.OutputDir) ? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "output") : _cfg.OutputDir;
                Directory.CreateDirectory(outDir);
                string ncPath = Path.Combine(outDir, (spec.part_name ?? "Part") + "_" + ctrl + ".nc");
                File.WriteAllText(ncPath, gcode, Encoding.ASCII);
                SetStatus("已输出 G 代码 [" + ctrl + " / Z0=" + _cfg.ZZeroMode + "]: " + ncPath);
                AppendLog("G 代码生成完成: " + ncPath);
            }
            catch (Exception ex) { MessageBox.Show("生成 G 代码失败: " + ex.Message); }
        }

        // === OPTIONAL AI HANDLERS ===
        private void OnCopyKeylessPrompt(object sender, EventArgs e)
        {
            SaveUiToConfig();
            Clipboard.SetText(PromptAndAiClient.BuildKeylessPrompt(_txtPrompt.Text, SelectedControllerCode(), SelectedZZeroMode(), !string.IsNullOrEmpty(_imagePath)));
            SetStatus("免 Key 提示词已复制到剪贴板！");
            MessageBox.Show("已复制提示词！粘贴到任意网页 AI 后，复制返回的 JSON 点【粘贴导入AI方案】即可。", "免 Key 模式", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void OnPasteJsonFromClipboard(object sender, EventArgs e)
        {
            try
            {
                var spec = JsonFormatter.DeserializeProject(Clipboard.GetText());
                SetCurrentSpec(spec, true);
                SetStatus("已导入 AI 方案: " + spec.part_name);
            }
            catch (Exception ex) { MessageBox.Show("导入失败: " + ex.Message); }
        }

        private void OnAiGenerateClick(object sender, EventArgs e)
        {
            SaveUiToConfig();
            string fullPrompt = "目标数控系统：" + SelectedControllerCode() + "\r\n用户需求：" + _txtPrompt.Text.Trim();
            SetBusy(true);
            _rightTabs.SelectedIndex = 3;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    string reply = PromptAndAiClient.CallChatCompletion(_cfg, fullPrompt, _imagePath, AppendLog);
                    var spec = JsonFormatter.DeserializeProject(reply);
                    BeginInvoke(new Action(() =>
                    {
                        SetCurrentSpec(spec, true);
                        SetStatus("AI 方案已生成并载入特征积木！");
                    }));
                }
                catch (Exception ex)
                {
                    AppendLog("AI 请求失败: " + ex.Message);
                    BeginInvoke(new Action(() => MessageBox.Show(ex.Message, "AI 接口提示", MessageBoxButtons.OK, MessageBoxIcon.Warning)));
                }
                finally { SetBusy(false); }
            });
        }

        private void OnRepairClick(object sender, EventArgs e)
        {
            SaveUiToConfig();
            string rp = PromptAndAiClient.BuildAutoRepairPrompt(_txtJson.Text, string.IsNullOrEmpty(_lastError) ? "请检查并优化 JSON 参数。" : _lastError);
            if (string.IsNullOrWhiteSpace(_cfg.ApiKey))
            {
                Clipboard.SetText(rp);
                MessageBox.Show("未配置 API Key，已复制纠错提示词到剪贴板。", "免 Key 自动纠错");
                return;
            }
            SetBusy(true);
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    string reply = PromptAndAiClient.CallChatCompletion(_cfg, rp, "", AppendLog);
                    var spec = JsonFormatter.DeserializeProject(reply);
                    BeginInvoke(new Action(() => { SetCurrentSpec(spec, true); SetStatus("AI 已修复方案！"); }));
                }
                catch (Exception ex) { AppendLog("修复失败: " + ex.Message); }
                finally { SetBusy(false); }
            });
        }

        // === HELPERS & CONFIG ===
        private string SelectedControllerCode()
        {
            if (_cmbController.SelectedIndex == 1) return "GSK_MILL";
            if (_cmbController.SelectedIndex == 2) return "FANUC_LATHE";
            if (_cmbController.SelectedIndex == 3) return "GSK_LATHE";
            return "FANUC_MILL";
        }

        private string SelectedZZeroMode() { return _cmbZZero.SelectedIndex == 1 ? "bottom" : "top"; }

        private void LoadConfigToUi()
        {
            _txtApiBase.Text = _cfg.ApiBaseUrl; _txtApiKey.Text = _cfg.ApiKey; _txtModel.Text = _cfg.TextModel;
            _txtVisionBase.Text = _cfg.VisionBaseUrl; _txtVisionKey.Text = _cfg.VisionApiKey; _txtVisionModel.Text = _cfg.VisionModel;
            _txtProgNum.Text = string.IsNullOrWhiteSpace(_cfg.ProgramNumber) ? "O0001" : _cfg.ProgramNumber;
            _txtOutDir.Text = _cfg.OutputDir;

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
            _cfg.ApiBaseUrl = _txtApiBase.Text.Trim(); _cfg.ApiKey = _txtApiKey.Text.Trim(); _cfg.TextModel = _txtModel.Text.Trim();
            _cfg.VisionBaseUrl = _txtVisionBase.Text.Trim(); _cfg.VisionApiKey = _txtVisionKey.Text.Trim(); _cfg.VisionModel = _txtVisionModel.Text.Trim();
            _cfg.Controller = SelectedControllerCode(); _cfg.ZZeroMode = SelectedZZeroMode();
            _cfg.ProgramNumber = _txtProgNum.Text.Trim(); _cfg.OutputDir = _txtOutDir.Text.Trim();
            _cfg.Save();
        }

        private void OnAiPresetChanged(object sender, EventArgs e)
        {
            string sel = _cmbAiPreset.SelectedItem != null ? _cmbAiPreset.SelectedItem.ToString() : "";
            if (sel == "DeepSeek") { _txtApiBase.Text = "https://api.deepseek.com/v1"; _txtModel.Text = "deepseek-chat"; }
            else if (sel.StartsWith("通义千问")) { _txtApiBase.Text = "https://dashscope.aliyuncs.com/compatible-mode/v1"; _txtModel.Text = "qwen-max"; }
            else if (sel.StartsWith("硅基流动")) { _txtApiBase.Text = "https://api.siliconflow.cn/v1"; _txtModel.Text = "deepseek-ai/DeepSeek-V3"; }
        }

        private void LoadPresetsList()
        {
            _cmbPreset.Items.Clear();
            _cmbPreset.Items.Add("-- 选择内置案例模板 --");
            string presetDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "presets");
            if (Directory.Exists(presetDir))
            {
                var files = Directory.GetFiles(presetDir, "*.json");
                Array.Sort(files);
                foreach (string f in files) _cmbPreset.Items.Add(Path.GetFileName(f));
            }
            _cmbPreset.SelectedIndex = 0;
        }

        private void OnPresetChanged(object sender, EventArgs e)
        {
            if (_cmbPreset.SelectedIndex <= 0) return;
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "presets", _cmbPreset.SelectedItem.ToString());
            if (!File.Exists(path)) return;
            try
            {
                var spec = JsonFormatter.DeserializeProject(File.ReadAllText(path, Encoding.UTF8));
                if (!string.IsNullOrEmpty(spec.description)) _txtPrompt.Text = spec.description;
                SetCurrentSpec(spec, true);
                SetStatus("已载入预设: " + spec.part_name + " — 可直接点【仅生成 3D 零件】或【全套加工】！");
            }
            catch { }
        }

        private void TestCatiaConnection()
        {
            SetBusy(true); _rightTabs.SelectedIndex = 3;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    object catia = ComHelper.ConnectOrLaunchCatia(AppendLog);
                    object sysCfg = ComHelper.GetProp(catia, "SystemConfiguration");
                    string ver = "V5R" + ComHelper.GetProp(sysCfg, "Release") + " SP" + ComHelper.GetProp(sysCfg, "ServicePack");
                    AppendLog("CATIA 连接成功！版本: " + ver);
                    SetStatus("已连接 CATIA " + ver);
                }
                catch (Exception ex) { AppendLog("连接失败: " + ex.Message); SetStatus("连接 CATIA 失败"); }
                finally { SetBusy(false); }
            });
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
            _btnPartOnly.Enabled = !busy;
            _btnFullCadCam.Enabled = !busy;
            _btnGCodeOnly.Enabled = !busy;
            _btnLocalParse.Enabled = !busy;
            _btnExtractImg.Enabled = !busy;
            _btnAiGenerate.Enabled = !busy;
            Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
        }
    }
}

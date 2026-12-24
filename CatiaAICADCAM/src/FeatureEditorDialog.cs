using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace CatiaAICADCAM
{
    public class FeatureEditorDialog : Form
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        public CadFeatureSpec Feature { get; private set; }

        private TextBox _txtName;
        private readonly Dictionary<string, TextBox> _numFields = new Dictionary<string, TextBox>();
        private CheckBox _chkThrough;
        private ComboBox _cmbHoleType;
        private TextBox _txtPoints;

        public FeatureEditorDialog(CadFeatureSpec feature, string title)
        {
            Feature = feature ?? new CadFeatureSpec();
            Text = title;
            Size = new Size(440, 470);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            Font = new Font("Microsoft YaHei UI", 9F);

            var panel = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(14) };
            int y = 12;

            AddRow(panel, "特征名称:", ref y, out _txtName, Feature.name);

            string t = (Feature.type ?? "").ToLowerInvariant();
            if (t == "pad_rect" || t == "pocket_rect")
            {
                AddNum(panel, "中心 X (mm):", "cx", Feature.cx, ref y);
                AddNum(panel, "中心 Y (mm):", "cy", Feature.cy, ref y);
                AddNum(panel, "长度 L (mm):", "length", Feature.length > 0 ? Feature.length : 60, ref y);
                AddNum(panel, "宽度 W (mm):", "width", Feature.width > 0 ? Feature.width : 40, ref y);
                AddNum(panel, "圆角 R (mm):", "corner_radius", Feature.corner_radius, ref y);
                if (t == "pad_rect")
                {
                    AddNum(panel, "底面 Z (mm):", "z_start", Feature.z_start, ref y);
                    AddNum(panel, "拉伸高度 H (mm):", "height", Feature.height > 0 ? Feature.height : 20, ref y);
                }
                else
                {
                    AddNum(panel, "顶面 Z (mm):", "z_top", Feature.z_top, ref y);
                    AddNum(panel, "凹槽深度 D (mm):", "depth", Feature.depth > 0 ? Feature.depth : 8, ref y);
                }
            }
            else if (t == "pad_circle" || t == "pocket_circle")
            {
                AddNum(panel, "圆心 X (mm):", "cx", Feature.cx, ref y);
                AddNum(panel, "圆心 Y (mm):", "cy", Feature.cy, ref y);
                AddNum(panel, "直径 Ø (mm):", "diameter", Feature.diameter > 0 ? Feature.diameter : 40, ref y);
                if (t == "pad_circle")
                {
                    AddNum(panel, "底面 Z (mm):", "z_start", Feature.z_start, ref y);
                    AddNum(panel, "拉伸高度 H (mm):", "height", Feature.height > 0 ? Feature.height : 20, ref y);
                }
                else
                {
                    AddNum(panel, "顶面 Z (mm):", "z_top", Feature.z_top, ref y);
                    AddNum(panel, "深度 D (mm):", "depth", Feature.depth > 0 ? Feature.depth : 10, ref y);
                }
            }
            else if (t == "pocket_slot")
            {
                AddNum(panel, "起点 X1 (mm):", "x1", Feature.x1, ref y);
                AddNum(panel, "起点 Y1 (mm):", "y1", Feature.y1, ref y);
                AddNum(panel, "终点 X2 (mm):", "x2", Feature.x2, ref y);
                AddNum(panel, "终点 Y2 (mm):", "y2", Feature.y2, ref y);
                AddNum(panel, "槽宽 W (mm):", "width", Feature.width > 0 ? Feature.width : 10, ref y);
                AddNum(panel, "顶面 Z (mm):", "z_top", Feature.z_top, ref y);
                AddNum(panel, "槽深 D (mm):", "depth", Feature.depth > 0 ? Feature.depth : 6, ref y);
            }
            else if (t == "hole")
            {
                AddNum(panel, "孔心 X (mm):", "x", Feature.x, ref y);
                AddNum(panel, "孔心 Y (mm):", "y", Feature.y, ref y);
                AddNum(panel, "顶面 Z (mm):", "z_top", Feature.z_top, ref y);
                AddNum(panel, "孔径 Ø (mm):", "diameter", Feature.diameter > 0 ? Feature.diameter : 8, ref y);
                AddNum(panel, "孔深 (mm):", "depth", Feature.depth > 0 ? Feature.depth : 20, ref y);
                AddHoleExtra(panel, ref y);
            }
            else if (t == "hole_pattern_circular")
            {
                AddNum(panel, "阵列圆心 X:", "cx", Feature.cx, ref y);
                AddNum(panel, "阵列圆心 Y:", "cy", Feature.cy, ref y);
                AddNum(panel, "分度圆 PCD:", "pcd", Feature.pcd > 0 ? Feature.pcd : 70, ref y);
                AddNum(panel, "孔数量:", "count", Feature.count > 0 ? Feature.count : 6, ref y);
                AddNum(panel, "起始角度(度):", "start_angle_deg", Feature.start_angle_deg, ref y);
                AddNum(panel, "顶面 Z (mm):", "z_top", Feature.z_top, ref y);
                AddNum(panel, "孔径 Ø (mm):", "diameter", Feature.diameter > 0 ? Feature.diameter : 8.5, ref y);
                AddNum(panel, "孔深 (mm):", "depth", Feature.depth > 0 ? Feature.depth : 20, ref y);
                AddHoleExtra(panel, ref y);
            }
            else if (t == "hole_pattern_rect")
            {
                AddNum(panel, "首孔 X0 (mm):", "x0", Feature.x0, ref y);
                AddNum(panel, "首孔 Y0 (mm):", "y0", Feature.y0, ref y);
                AddNum(panel, "X方向数量 nx:", "nx", Feature.nx > 0 ? Feature.nx : 2, ref y);
                AddNum(panel, "Y方向数量 ny:", "ny", Feature.ny > 0 ? Feature.ny : 2, ref y);
                AddNum(panel, "X间距 dx:", "dx", Feature.dx > 0 ? Feature.dx : 76, ref y);
                AddNum(panel, "Y间距 dy:", "dy", Feature.dy > 0 ? Feature.dy : 56, ref y);
                AddNum(panel, "顶面 Z (mm):", "z_top", Feature.z_top, ref y);
                AddNum(panel, "孔径 Ø (mm):", "diameter", Feature.diameter > 0 ? Feature.diameter : 8, ref y);
                AddNum(panel, "孔深 (mm):", "depth", Feature.depth > 0 ? Feature.depth : 20, ref y);
                AddHoleExtra(panel, ref y);
            }
            else if (t == "shaft_revolve" || t == "groove_revolve" || t == "pad_polygon" || t == "pocket_polygon")
            {
                bool isRev = (t == "shaft_revolve" || t == "groove_revolve");
                if (t == "pad_polygon")
                {
                    AddNum(panel, "底面 Z (mm):", "z_start", Feature.z_start, ref y);
                    AddNum(panel, "拉伸高度 H:", "height", Feature.height > 0 ? Feature.height : 15, ref y);
                }
                else if (t == "pocket_polygon")
                {
                    AddNum(panel, "顶面 Z (mm):", "z_top", Feature.z_top, ref y);
                    AddNum(panel, "凹槽深度 D:", "depth", Feature.depth > 0 ? Feature.depth : 8, ref y);
                }

                panel.Controls.Add(new Label
                {
                    Text = isRev ? "轮廓点列（每行 Z, 半径R）：" : "多边形顶点（每行 X, Y）：",
                    Left = 14, Top = y, Width = 380
                });
                y += 22;
                _txtPoints = new TextBox { Left = 14, Top = y, Width = 380, Height = 160, Multiline = true, ScrollBars = ScrollBars.Vertical, Font = new Font("Consolas", 9.5F) };
                var srcPts = isRev ? Feature.profile : Feature.points;
                if (srcPts != null)
                {
                    var lines = new List<string>();
                    foreach (var p in srcPts)
                        if (p != null && p.Count >= 2)
                            lines.Add(p[0].ToString("0.###", Inv) + ", " + p[1].ToString("0.###", Inv));
                    _txtPoints.Text = string.Join("\r\n", lines.ToArray());
                }
                panel.Controls.Add(_txtPoints);
                y += 168;
            }

            var btnBar = new Panel { Dock = DockStyle.Bottom, Height = 46, BackColor = Color.FromArgb(242, 244, 248) };
            var btnOk = new Button { Text = "确定保存", Left = 220, Top = 8, Width = 92, Height = 30, BackColor = Color.FromArgb(32, 148, 86), ForeColor = Color.White, FlatStyle = FlatStyle.Flat, DialogResult = DialogResult.OK };
            var btnCancel = new Button { Text = "取消", Left = 320, Top = 8, Width = 82, Height = 30, DialogResult = DialogResult.Cancel };
            btnOk.Click += (s, e) => ApplyValues();
            btnBar.Controls.AddRange(new Control[] { btnOk, btnCancel });
            AcceptButton = btnOk;
            CancelButton = btnCancel;

            Controls.Add(panel);
            Controls.Add(btnBar);
        }

        private void AddRow(Panel p, string label, ref int y, out TextBox tb, string val)
        {
            p.Controls.Add(new Label { Text = label, Left = 14, Top = y + 3, Width = 135 });
            tb = new TextBox { Left = 155, Top = y, Width = 235, Text = val ?? "" };
            p.Controls.Add(tb);
            y += 30;
        }

        private void AddNum(Panel p, string label, string key, double val, ref int y)
        {
            TextBox tb;
            AddRow(p, label, ref y, out tb, val.ToString("0.###", Inv));
            _numFields[key] = tb;
        }

        private void AddHoleExtra(Panel p, ref int y)
        {
            _chkThrough = new CheckBox { Text = "通孔 (贯穿到底)", Left = 155, Top = y, Width = 180, Checked = Feature.through };
            p.Controls.Add(_chkThrough);
            y += 28;
            p.Controls.Add(new Label { Text = "孔类型:", Left = 14, Top = y + 3, Width = 135 });
            _cmbHoleType = new ComboBox { Left = 155, Top = y, Width = 235, DropDownStyle = ComboBoxStyle.DropDownList };
            _cmbHoleType.Items.AddRange(new object[] { "simple", "counterbored", "countersunk", "tapped" });
            int idx = _cmbHoleType.Items.IndexOf((Feature.hole_type ?? "simple").ToLowerInvariant());
            _cmbHoleType.SelectedIndex = idx >= 0 ? idx : 0;
            p.Controls.Add(_cmbHoleType);
            y += 30;
            AddNum(p, "沉头直径(可选):", "cb_diameter", Feature.cb_diameter, ref y);
            AddNum(p, "沉头深度(可选):", "cb_depth", Feature.cb_depth, ref y);
        }

        private double GetN(string key, double cur)
        {
            TextBox tb;
            if (!_numFields.TryGetValue(key, out tb)) return cur;
            double v;
            return double.TryParse(tb.Text.Trim(), NumberStyles.Float, Inv, out v) ? v : cur;
        }

        private void ApplyValues()
        {
            Feature.name = _txtName.Text.Trim();
            Feature.cx = GetN("cx", Feature.cx);
            Feature.cy = GetN("cy", Feature.cy);
            Feature.x = GetN("x", Feature.x);
            Feature.y = GetN("y", Feature.y);
            Feature.x1 = GetN("x1", Feature.x1);
            Feature.y1 = GetN("y1", Feature.y1);
            Feature.x2 = GetN("x2", Feature.x2);
            Feature.y2 = GetN("y2", Feature.y2);
            Feature.length = GetN("length", Feature.length);
            Feature.width = GetN("width", Feature.width);
            Feature.height = GetN("height", Feature.height);
            Feature.depth = GetN("depth", Feature.depth);
            Feature.diameter = GetN("diameter", Feature.diameter);
            Feature.corner_radius = GetN("corner_radius", Feature.corner_radius);
            Feature.z_start = GetN("z_start", Feature.z_start);
            Feature.z_top = GetN("z_top", Feature.z_top);
            Feature.pcd = GetN("pcd", Feature.pcd);
            Feature.count = (int)GetN("count", Feature.count);
            Feature.start_angle_deg = GetN("start_angle_deg", Feature.start_angle_deg);
            Feature.x0 = GetN("x0", Feature.x0);
            Feature.y0 = GetN("y0", Feature.y0);
            Feature.nx = (int)GetN("nx", Feature.nx);
            Feature.ny = (int)GetN("ny", Feature.ny);
            Feature.dx = GetN("dx", Feature.dx);
            Feature.dy = GetN("dy", Feature.dy);
            Feature.cb_diameter = GetN("cb_diameter", Feature.cb_diameter);
            Feature.cb_depth = GetN("cb_depth", Feature.cb_depth);

            if (_chkThrough != null) Feature.through = _chkThrough.Checked;
            if (_cmbHoleType != null && _cmbHoleType.SelectedItem != null)
                Feature.hole_type = _cmbHoleType.SelectedItem.ToString();

            if (_txtPoints != null)
            {
                var pts = new List<List<double>>();
                string[] lines = _txtPoints.Text.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                foreach (string ln in lines)
                {
                    string[] sp = ln.Split(new char[] { ',', ' ', '\t', ';' }, StringSplitOptions.RemoveEmptyEntries);
                    double a, b;
                    if (sp.Length >= 2 && double.TryParse(sp[0], NumberStyles.Float, Inv, out a) && double.TryParse(sp[1], NumberStyles.Float, Inv, out b))
                        pts.Add(new List<double> { a, b });
                }
                string t = (Feature.type ?? "").ToLowerInvariant();
                if (t == "shaft_revolve" || t == "groove_revolve") Feature.profile = pts;
                else Feature.points = pts;
            }
        }
    }
}

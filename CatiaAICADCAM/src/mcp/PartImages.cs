using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Web.Script.Serialization;

namespace CatiaAICADCAM.Mcp
{
    internal static class PartImages
    {
        // CATIA's seven built-in cameras are indexed independently of the UI language.
        internal static readonly string[] Views = { "saved", "isometric", "front", "back", "left", "right", "top", "bottom" };

        private static byte[] Encode(Bitmap bitmap)
        {
            using (var memory = new MemoryStream())
            {
                bitmap.Save(memory, ImageFormat.Png);
                return memory.ToArray();
            }
        }

        internal static McpAnswer Preview(PartProjectSpec plan, string template)
        {
            using (var diagram = new PlanPreview { Size = new Size(960, 480) })
            using (var output = new Bitmap(960, 480, PixelFormat.Format24bppRgb))
            {
                diagram.UpdatePlan(plan);
                if (!diagram.HasGeometry) throw new ArgumentException("此模板无法生成轮廓预览，请使用 CATIA 实际视图。");
                diagram.DrawToBitmap(output, diagram.ClientRectangle);
                return new McpAnswer {
                    Png = Encode(output),
                    Text = new JavaScriptSerializer().Serialize(new {
                        kind = "input_diagram", template = template, part_name = plan.part_name,
                        parameters_mm = plan.surface_workflow.parameters_mm,
                        title = diagram.Caption, description = diagram.Description,
                        note = "仅示意输入轮廓。修剪、加厚、孔和圆角结果须在生成后查看。",
                        width = output.Width, height = output.Height
                    })
                };
            }
        }

        internal static McpAnswer Capture(string path, string view)
        {
            int index = Array.IndexOf(Views, view);
            if (index < 0) throw new ArgumentException("可用视角为 " + string.Join(", ", Views));
            return NativePart.WithCopy(path, true, (catia, doc) =>
            {
                ComHelper.Call(doc, "Activate");
                object window = ComHelper.GetProp(catia, "ActiveWindow");
                // catWindowGeomOnly applies to the throwaway document, never the user's window.
                try { ComHelper.SetProp(window, "Layout", 1); }
                catch (Exception) { Console.Error.WriteLine("此窗口不支持隐藏特征树，保留原布局。"); }
                object viewer = ComHelper.GetProp(window, "ActiveViewer");
                string label = "saved";
                if (index != 0)
                {
                    object cameras = ComHelper.GetProp(doc, "Cameras");
                    object camera = ComHelper.Call(cameras, "Item", index);
                    label = Convert.ToString(ComHelper.GetProp(camera, "Name"));
                    ComHelper.SetProp(viewer, "Viewpoint3D", ComHelper.GetProp(camera, "Viewpoint3D"));
                }
                ComHelper.Call(viewer, "Reframe");
                ComHelper.Call(viewer, "Update");
                string temp = Path.Combine(Path.GetTempPath(), "catia-view-" + Guid.NewGuid().ToString("N") + ".bmp");
                try
                {
                    // CatCaptureFormat.catCaptureFormatBMP = 4, never a screen or desktop capture.
                    ComHelper.Call(viewer, "CaptureToFile", 4, temp);
                    if (!File.Exists(temp)) throw new IOException("CATIA 未返回视图。请检查可见的三维窗口。");
                    using (var original = new Bitmap(temp))
                    {
                        double scale = Math.Min(1.0, 1024.0 / Math.Max(original.Width, original.Height));
                        int w = Math.Max(1, (int)Math.Round(original.Width * scale));
                        int h = Math.Max(1, (int)Math.Round(original.Height * scale));
                        using (var png = new Bitmap(w, h, PixelFormat.Format24bppRgb))
                        {
                            using (var g = Graphics.FromImage(png))
                            {
                                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                                g.DrawImage(original, 0, 0, w, h);
                            }
                            return new McpAnswer {
                                Png = Encode(png),
                                Text = new JavaScriptSerializer().Serialize(new {
                                    kind = "catia_viewport", source_path = path, view = view, camera = label, width = w, height = h
                                })
                            };
                        }
                    }
                }
                finally
                {
                    if (File.Exists(temp)) File.Delete(temp);
                }
            });
        }
    }
}

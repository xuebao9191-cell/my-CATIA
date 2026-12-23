using System;
using System.Collections.Generic;

namespace CatiaAICADCAM
{
    public struct ToolMove
    {
        public double X, Y, Z;
        public bool IsRapid;
        public double Feed;
        public ToolMove(double x, double y, double z, bool isRapid, double feed)
        {
            X = x; Y = y; Z = z; IsRapid = isRapid; Feed = feed;
        }
    }

    public static class CamToolpathEngine
    {
        public static List<double> ComputeZLayers(double zTop, double zBottom, double stepdown)
        {
            var layers = new List<double>();
            double sd = stepdown > 0.05 ? stepdown : 2.0;
            if (Math.Abs(zTop - zBottom) < 0.01)
            {
                layers.Add(zBottom);
                return layers;
            }
            double zCur = zTop - sd;
            while (zCur > zBottom + 0.01)
            {
                layers.Add(zCur);
                zCur -= sd;
            }
            layers.Add(zBottom);
            return layers;
        }

        public static List<ToolMove> GenerateFacing(CamOperationSpec op, double zSafe)
        {
            var moves = new List<ToolMove>();
            double td = op.tool_diameter > 0.5 ? op.tool_diameter : 10.0;
            double ae = op.stepover > 0.2 ? op.stepover : (td * 0.7);
            double fCut = op.feed_cut > 1 ? op.feed_cut : 500.0;
            double fPlunge = op.feed_plunge > 1 ? op.feed_plunge : 180.0;
            double lead = td * 0.6 + 2.0;

            double xMin = Math.Min(op.x_min, op.x_max);
            double xMax = Math.Max(op.x_min, op.x_max);
            double yMin = Math.Min(op.y_min, op.y_max);
            double yMax = Math.Max(op.y_min, op.y_max);
            double xStart = xMin - lead;
            double xEnd = xMax + lead;

            var zLayers = ComputeZLayers(op.z_top, op.z_bottom, op.stepdown > 0 ? op.stepdown : 1.0);
            foreach (double z in zLayers)
            {
                double yCur = yMin + td * 0.35;
                double yLimit = yMax - td * 0.35;
                if (yCur > yLimit) yCur = (yMin + yMax) / 2.0;

                moves.Add(new ToolMove(xStart, yCur, zSafe, true, 0));
                moves.Add(new ToolMove(xStart, yCur, z + 2.0, true, 0));
                moves.Add(new ToolMove(xStart, yCur, z, false, fPlunge));

                bool forward = true;
                int guard = 0;
                while (guard++ < 200)
                {
                    double xTarget = forward ? xEnd : xStart;
                    moves.Add(new ToolMove(xTarget, yCur, z, false, fCut));
                    if (yCur >= yLimit - 1e-4) break;
                    yCur = Math.Min(yCur + ae, yLimit);
                    moves.Add(new ToolMove(xTarget, yCur, z, false, fCut));
                    forward = !forward;
                }
                var last = moves[moves.Count - 1];
                moves.Add(new ToolMove(last.X, last.Y, zSafe, true, 0));
            }
            return moves;
        }

        private static void AddRoundedRectLoop(List<ToolMove> moves, double cx, double cy, double hx, double hy, double cornerR, double z, double feed)
        {
            double r = Math.Max(0.0, Math.Min(cornerR, Math.Min(hx, hy)));
            if (r < 0.05)
            {
                moves.Add(new ToolMove(cx - hx, cy - hy, z, false, feed));
                moves.Add(new ToolMove(cx + hx, cy - hy, z, false, feed));
                moves.Add(new ToolMove(cx + hx, cy + hy, z, false, feed));
                moves.Add(new ToolMove(cx - hx, cy + hy, z, false, feed));
                moves.Add(new ToolMove(cx - hx, cy - hy, z, false, feed));
                return;
            }
            double ix = hx - r;
            double iy = hy - r;
            int segs = 4;

            moves.Add(new ToolMove(cx - ix, cy - hy, z, false, feed));
            moves.Add(new ToolMove(cx + ix, cy - hy, z, false, feed));
            for (int s = 1; s <= segs; s++)
            {
                double a = -Math.PI / 2.0 + (Math.PI / 2.0) * s / segs;
                moves.Add(new ToolMove(cx + ix + r * Math.Cos(a), cy - iy + r * Math.Sin(a), z, false, feed));
            }
            moves.Add(new ToolMove(cx + hx, cy + iy, z, false, feed));
            for (int s = 1; s <= segs; s++)
            {
                double a = (Math.PI / 2.0) * s / segs;
                moves.Add(new ToolMove(cx + ix + r * Math.Cos(a), cy + iy + r * Math.Sin(a), z, false, feed));
            }
            moves.Add(new ToolMove(cx - ix, cy + hy, z, false, feed));
            for (int s = 1; s <= segs; s++)
            {
                double a = Math.PI / 2.0 + (Math.PI / 2.0) * s / segs;
                moves.Add(new ToolMove(cx - ix + r * Math.Cos(a), cy + iy + r * Math.Sin(a), z, false, feed));
            }
            moves.Add(new ToolMove(cx - hx, cy - iy, z, false, feed));
            for (int s = 1; s <= segs; s++)
            {
                double a = Math.PI + (Math.PI / 2.0) * s / segs;
                moves.Add(new ToolMove(cx - ix + r * Math.Cos(a), cy - iy + r * Math.Sin(a), z, false, feed));
            }
        }

        public static List<ToolMove> GeneratePocketRect(CamOperationSpec op, double zSafe)
        {
            var moves = new List<ToolMove>();
            double td = op.tool_diameter > 0.5 ? op.tool_diameter : 8.0;
            double tr = td / 2.0;
            double ae = op.stepover > 0.2 ? op.stepover : (td * 0.6);
            double fCut = op.feed_cut > 1 ? op.feed_cut : 400.0;
            double fPlunge = op.feed_plunge > 1 ? op.feed_plunge : 150.0;

            double maxHx = Math.Max(0.2, op.length / 2.0 - tr - op.finish_allowance);
            double maxHy = Math.Max(0.2, op.width / 2.0 - tr - op.finish_allowance);
            double effR = Math.Max(0.0, op.corner_radius - tr);
            double maxSpan = Math.Min(maxHx, maxHy);

            var offsets = new List<double>();
            double d = 0.0;
            while (d < maxSpan - 0.5)
            {
                offsets.Add(d);
                d += ae;
            }
            if (offsets.Count == 0 || Math.Abs(offsets[offsets.Count - 1] - maxSpan) > 0.05)
                offsets.Add(maxSpan);

            var zLayers = ComputeZLayers(op.z_top, op.z_bottom, op.stepdown);
            moves.Add(new ToolMove(op.cx, op.cy, zSafe, true, 0));

            foreach (double z in zLayers)
            {
                moves.Add(new ToolMove(op.cx, op.cy, z + Math.Max(2.0, op.stepdown) + 1.0, true, 0));
                moves.Add(new ToolMove(op.cx, op.cy, z, false, fPlunge));

                foreach (double off in offsets)
                {
                    double frac = maxSpan > 1e-6 ? (off / maxSpan) : 1.0;
                    double hx = Math.Max(0.2, maxHx - (maxSpan - off));
                    double hy = Math.Max(0.2, maxHy - (maxSpan - off));
                    AddRoundedRectLoop(moves, op.cx, op.cy, hx, hy, effR * frac, z, fCut);
                }

                var last = moves[moves.Count - 1];
                moves.Add(new ToolMove(last.X, last.Y, z + 2.0, true, 0));
            }
            var endPt = moves[moves.Count - 1];
            moves.Add(new ToolMove(endPt.X, endPt.Y, zSafe, true, 0));
            return moves;
        }

        public static List<ToolMove> GeneratePocketCircle(CamOperationSpec op, double zSafe)
        {
            var moves = new List<ToolMove>();
            double td = op.tool_diameter > 0.5 ? op.tool_diameter : 8.0;
            double tr = td / 2.0;
            double ae = op.stepover > 0.2 ? op.stepover : (td * 0.6);
            double fCut = op.feed_cut > 1 ? op.feed_cut : 400.0;
            double fPlunge = op.feed_plunge > 1 ? op.feed_plunge : 150.0;

            double maxR = Math.Max(0.2, op.diameter / 2.0 - tr - op.finish_allowance);
            var radii = new List<double>();
            double r = Math.Min(ae, maxR);
            while (r < maxR - 0.1)
            {
                radii.Add(r);
                r += ae;
            }
            radii.Add(maxR);

            var zLayers = ComputeZLayers(op.z_top, op.z_bottom, op.stepdown);
            int circleSegs = 24;
            moves.Add(new ToolMove(op.cx, op.cy, zSafe, true, 0));

            foreach (double z in zLayers)
            {
                moves.Add(new ToolMove(op.cx, op.cy, z + Math.Max(2.0, op.stepdown) + 1.0, true, 0));
                moves.Add(new ToolMove(op.cx, op.cy, z, false, fPlunge));

                foreach (double cr in radii)
                {
                    moves.Add(new ToolMove(op.cx + cr, op.cy, z, false, fCut));
                    for (int s = 1; s <= circleSegs; s++)
                    {
                        double a = 2.0 * Math.PI * s / circleSegs;
                        moves.Add(new ToolMove(op.cx + cr * Math.Cos(a), op.cy + cr * Math.Sin(a), z, false, fCut));
                    }
                }
                var last = moves[moves.Count - 1];
                moves.Add(new ToolMove(last.X, last.Y, z + 2.0, true, 0));
            }
            var endPt = moves[moves.Count - 1];
            moves.Add(new ToolMove(endPt.X, endPt.Y, zSafe, true, 0));
            return moves;
        }

        public static List<ToolMove> GenerateContourRect(CamOperationSpec op, double zSafe)
        {
            var moves = new List<ToolMove>();
            double td = op.tool_diameter > 0.5 ? op.tool_diameter : 10.0;
            double tr = td / 2.0;
            bool inside = (op.side ?? "outside").Equals("inside", StringComparison.OrdinalIgnoreCase);
            double sign = inside ? -1.0 : 1.0;

            double hx = Math.Max(0.5, op.length / 2.0 + sign * (tr + op.finish_allowance));
            double hy = Math.Max(0.5, op.width / 2.0 + sign * (tr + op.finish_allowance));
            double effR = inside ? Math.Max(0.0, op.corner_radius - tr) : (op.corner_radius + tr);
            double fCut = op.feed_cut > 1 ? op.feed_cut : 400.0;
            double fPlunge = op.feed_plunge > 1 ? op.feed_plunge : 150.0;

            double sx = op.cx - (hx - effR);
            double sy = op.cy - hy - (inside ? 0.0 : 3.0);

            var zLayers = ComputeZLayers(op.z_top, op.z_bottom, op.stepdown);
            moves.Add(new ToolMove(sx, sy, zSafe, true, 0));

            double prevZ = op.z_top;
            foreach (double z in zLayers)
            {
                moves.Add(new ToolMove(sx, sy, prevZ + 2.0, true, 0));
                moves.Add(new ToolMove(sx, sy, z, false, fPlunge));
                AddRoundedRectLoop(moves, op.cx, op.cy, hx, hy, effR, z, fCut);
                var last = moves[moves.Count - 1];
                moves.Add(new ToolMove(last.X, last.Y, prevZ + 2.0, true, 0));
                prevZ = z;
            }
            var endPt = moves[moves.Count - 1];
            moves.Add(new ToolMove(endPt.X, endPt.Y, zSafe, true, 0));
            return moves;
        }

        public static List<ToolMove> GenerateContourCircle(CamOperationSpec op, double zSafe)
        {
            var moves = new List<ToolMove>();
            double td = op.tool_diameter > 0.5 ? op.tool_diameter : 10.0;
            double tr = td / 2.0;
            bool inside = (op.side ?? "outside").Equals("inside", StringComparison.OrdinalIgnoreCase);
            double cr = inside ? Math.Max(0.2, op.diameter / 2.0 - tr - op.finish_allowance) : (op.diameter / 2.0 + tr + op.finish_allowance);
            double fCut = op.feed_cut > 1 ? op.feed_cut : 400.0;
            double fPlunge = op.feed_plunge > 1 ? op.feed_plunge : 150.0;

            double leadX = op.cx + cr + (inside ? 0.0 : 3.0);
            var zLayers = ComputeZLayers(op.z_top, op.z_bottom, op.stepdown);
            int segs = 32;

            moves.Add(new ToolMove(leadX, op.cy, zSafe, true, 0));
            double prevZ = op.z_top;
            foreach (double z in zLayers)
            {
                moves.Add(new ToolMove(leadX, op.cy, prevZ + 2.0, true, 0));
                moves.Add(new ToolMove(leadX, op.cy, z, false, fPlunge));
                moves.Add(new ToolMove(op.cx + cr, op.cy, z, false, fCut));
                for (int s = 1; s <= segs; s++)
                {
                    double a = 2.0 * Math.PI * s / segs;
                    moves.Add(new ToolMove(op.cx + cr * Math.Cos(a), op.cy + cr * Math.Sin(a), z, false, fCut));
                }
                moves.Add(new ToolMove(leadX, op.cy, z, false, fCut));
                moves.Add(new ToolMove(leadX, op.cy, prevZ + 2.0, true, 0));
                prevZ = z;
            }
            moves.Add(new ToolMove(leadX, op.cy, zSafe, true, 0));
            return moves;
        }

        public static List<ToolMove> GenerateSlot(CamOperationSpec op, double zSafe)
        {
            var moves = new List<ToolMove>();
            double td = op.tool_diameter > 0.5 ? op.tool_diameter : 6.0;
            double fCut = op.feed_cut > 1 ? op.feed_cut : 300.0;
            double fPlunge = op.feed_plunge > 1 ? op.feed_plunge : 120.0;

            double dx = op.x2 - op.x1, dy = op.y2 - op.y1;
            double len = Math.Sqrt(dx * dx + dy * dy);
            double nx = len > 1e-4 ? -dy / len : 0.0;
            double ny = len > 1e-4 ? dx / len : 1.0;
            double sideOff = Math.Max(0.0, (op.width - td) / 2.0);

            var zLayers = ComputeZLayers(op.z_top, op.z_bottom, op.stepdown);
            moves.Add(new ToolMove(op.x1, op.y1, zSafe, true, 0));
            double prevZ = op.z_top;
            foreach (double z in zLayers)
            {
                moves.Add(new ToolMove(op.x1, op.y1, prevZ + 2.0, true, 0));
                moves.Add(new ToolMove(op.x1, op.y1, z, false, fPlunge));
                // Center pass
                moves.Add(new ToolMove(op.x2, op.y2, z, false, fCut));
                if (sideOff > 0.05)
                {
                    // Expand to slot width walls
                    moves.Add(new ToolMove(op.x2 + nx * sideOff, op.y2 + ny * sideOff, z, false, fCut));
                    moves.Add(new ToolMove(op.x1 + nx * sideOff, op.y1 + ny * sideOff, z, false, fCut));
                    moves.Add(new ToolMove(op.x1 - nx * sideOff, op.y1 - ny * sideOff, z, false, fCut));
                    moves.Add(new ToolMove(op.x2 - nx * sideOff, op.y2 - ny * sideOff, z, false, fCut));
                    moves.Add(new ToolMove(op.x2, op.y2, z, false, fCut));
                }
                moves.Add(new ToolMove(op.x1, op.y1, z, false, fCut));
                moves.Add(new ToolMove(op.x1, op.y1, prevZ + 2.0, true, 0));
                prevZ = z;
            }
            moves.Add(new ToolMove(op.x1, op.y1, zSafe, true, 0));
            return moves;
        }

        public static List<ToolMove> GenerateContourPolygon(CamOperationSpec op, double zSafe)
        {
            var moves = new List<ToolMove>();
            if (op.points == null || op.points.Count < 3) return moves;
            double fCut = op.feed_cut > 1 ? op.feed_cut : 350.0;
            double fPlunge = op.feed_plunge > 1 ? op.feed_plunge : 150.0;
            var zLayers = ComputeZLayers(op.z_top, op.z_bottom, op.stepdown);

            double sx = op.points[0][0], sy = op.points[0][1];
            moves.Add(new ToolMove(sx, sy, zSafe, true, 0));
            double prevZ = op.z_top;
            foreach (double z in zLayers)
            {
                moves.Add(new ToolMove(sx, sy, prevZ + 2.0, true, 0));
                moves.Add(new ToolMove(sx, sy, z, false, fPlunge));
                for (int i = 1; i < op.points.Count; i++)
                    moves.Add(new ToolMove(op.points[i][0], op.points[i][1], z, false, fCut));
                moves.Add(new ToolMove(sx, sy, z, false, fCut));
                moves.Add(new ToolMove(sx, sy, prevZ + 2.0, true, 0));
                prevZ = z;
            }
            moves.Add(new ToolMove(sx, sy, zSafe, true, 0));
            return moves;
        }
    }
}

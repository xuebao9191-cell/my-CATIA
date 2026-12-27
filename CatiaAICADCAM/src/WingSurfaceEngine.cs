using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace CatiaAICADCAM
{
    internal sealed class WingSurfaceEngine
    {
        private readonly object _part;
        private readonly object _factory;

        private WingSurfaceEngine(object part)
        {
            _part = part;
            _factory = ComHelper.GetProp(part, "HybridShapeFactory");
        }

        internal static ExecutionResult Execute(PartProjectSpec project, string outDir, Action<string> log)
        {
            WingSurfaceSpec spec = project.wing_surface;
            IList<WingStationSpec> stations = GetValidatedStations(project, spec);
            outDir = Path.GetFullPath(outDir);
            Directory.CreateDirectory(outDir);
            string name = CatiaCadEngine.SafeName(project.part_name, "Wing", 1);
            string path = Path.Combine(outDir, name + ".CATPart");
            PipelineRunner.CheckNewFile(path);

            log(string.Format(CultureInfo.InvariantCulture, "开始生成 NACA 4412 机翼：{0} 个截面、{1} 段曲面。", stations.Count, stations.Count - 1));
            object catia = ComHelper.ConnectOrLaunchCatia(log, false);
            object doc = ComHelper.Call(ComHelper.GetProp(catia, "Documents"), "Add", "Part");
            object part = ComHelper.GetProp(doc, "Part");
            var engine = new WingSurfaceEngine(part);

            object refreshDisplay = ComHelper.GetProp(catia, "RefreshDisplay");
            double area;
            bool saved = false;
            try
            {
                ComHelper.SetProp(catia, "RefreshDisplay", false);
                object surface = engine.Build(doc, spec, stations, log);
                object spa = ComHelper.Call(doc, "GetWorkbench", "SPAWorkbench");
                object measurable = ComHelper.Call(spa, "GetMeasurable", engine.Reference(surface));
                area = Convert.ToDouble(ComHelper.GetProp(measurable, "Area"), CultureInfo.InvariantCulture);
                if (!IsFinite(area) || area <= 0)
                    throw new InvalidOperationException("CATIA 未测得有效的机翼曲面面积。");

                PipelineRunner.CheckNewFile(path);
                ComHelper.Call(doc, "SaveAs", path);
                saved = true;
            }
            finally
            {
                ComHelper.SetProp(catia, "RefreshDisplay", refreshDisplay);
                if (!saved)
                    ComHelper.Call(doc, "Close");
            }

            ComHelper.Call(doc, "Activate");
            object viewer = ComHelper.GetProp(ComHelper.GetProp(catia, "ActiveWindow"), "ActiveViewer");
            ComHelper.Call(viewer, "Reframe");
            log(string.Format(CultureInfo.InvariantCulture, "机翼曲面已保存，面积 {0:0.0000} m²：{1}", area, path));
            return new ExecutionResult
            {
                Success = true,
                PartPath = path,
                SurfaceAreaM2 = area,
                CreatedFeatureCount = stations.Count == 2 ? 1 : stations.Count
            };
        }

        private object Build(object doc, WingSurfaceSpec spec, IList<WingStationSpec> stations, Action<string> log)
        {
            object referenceGeometry = AddGeometrySet(_part, "Wing references");
            object profile = AddGeometrySet(_part, "NACA 4412 master profile");
            object sections = AddGeometrySet(_part, stations.Count == 2 ? "Root and tip sections" : "Wing station sections");
            object surfaces = AddGeometrySet(_part, "Wing surface");
            object origin = ComHelper.GetProp(_part, "OriginElements");
            object xy = ComHelper.GetProp(origin, "PlaneXY");
            object yz = ComHelper.GetProp(origin, "PlaneYZ");
            object zx = ComHelper.GetProp(origin, "PlaneZX");
            object xDirection = ComHelper.Call(_factory, "AddNewDirectionByCoord", 1.0, 0.0, 0.0);
            object yDirection = ComHelper.Call(_factory, "AddNewDirectionByCoord", 0.0, 1.0, 0.0);
            object outline, masterLeadingEdge;
            BuildAirfoilProfile(profile, xDirection, out outline, out masterLeadingEdge);
            object twistAxis = Axis(profile, "Airfoil twist axis", masterLeadingEdge, yDirection);
            object previousEdge = Point(referenceGeometry, "Root leading edge", spec.root_x_mm, spec.root_y_mm, spec.root_z_mm);
            object previousSection = Section(sections, "Root", outline, masterLeadingEdge, twistAxis, previousEdge,
                stations[0].chord_mm, stations[0].incidence_deg);
            var lofts = new List<object>();
            for (int i = 1; i < stations.Count; i++)
            {
                WingStationSpec station = stations[i];
                string segmentName = "Panel " + i.ToString("00", CultureInfo.InvariantCulture);
                string stationName = i == stations.Count - 1 ? "Tip" : "Station " + i.ToString("00", CultureInfo.InvariantCulture);
                object guide = SegmentGuide(referenceGeometry, origin, previousEdge, station, segmentName);
                object position = Point(referenceGeometry, stationName + " span station", 0.0, spec.root_y_mm + station.span_mm, 0.0);
                object sectionPlane = PlaneThroughPoint(referenceGeometry, stationName + " section plane", zx, position);
                object edge = Intersection(referenceGeometry, stationName + " leading edge", guide, sectionPlane);
                object section = Section(sections, stationName, outline, masterLeadingEdge, twistAxis, edge,
                    station.chord_mm, station.incidence_deg);
                string loftName = stations.Count == 2 ? "Wing multi-section surface" : segmentName + " multi-section surface";
                lofts.Add(Loft(surfaces, loftName, previousSection, section, previousEdge, edge, guide));
                log(string.Format(CultureInfo.InvariantCulture, "第 {0} 段：站位 {1:g}–{2:g} mm，上反 {3:g}°，后掠 {4:g}°。",
                    i, stations[i - 1].span_mm, station.span_mm, station.dihedral_deg, station.sweep_deg));
                previousEdge = edge;
                previousSection = section;
            }

            object surface = lofts.Count == 1 ? lofts[0] : JoinLofts(surfaces, lofts);
            ComHelper.Call(_part, "Update");
            if (!Convert.ToBoolean(ComHelper.Call(_part, "IsUpToDate", surface)))
                throw new InvalidOperationException("CATIA 未能更新机翼曲面。");

            var hidden = new List<object> { referenceGeometry, profile, sections, xy, yz, zx };
            if (lofts.Count > 1)
                hidden.AddRange(lofts);
            object selection = ComHelper.GetProp(doc, "Selection");
            ComHelper.Call(selection, "Clear");
            foreach (object item in hidden)
                ComHelper.Call(selection, "Add", item);
            ComHelper.Call(ComHelper.GetProp(selection, "VisProperties"), "SetShow", 1);
            ComHelper.Call(selection, "Clear");
            ComHelper.SetProp(_part, "InWorkObject", surface);
            return surface;
        }

        private void BuildAirfoilProfile(object profile, object xDirection, out object outline, out object leadingEdge)
        {
            object points = AddGeometrySet(profile, "Airfoil interpolation points");
            object spline = ComHelper.Call(_factory, "AddNewSpline");
            ComHelper.Call(spline, "SetClosing", 0);
            const int intervals = 70;
            object upperTail = null;
            object lowerTail = null;
            for (int i = intervals; i >= -intervals; i--)
            {
                double x = (1.0 - Math.Cos(Math.PI * Math.Abs(i) / intervals)) / 2.0;
                double profileX, profileZ;
                AirfoilPoint(x, i >= 0, out profileX, out profileZ);
                string pointName = "Point_" + (intervals - i + 1).ToString("000", CultureInfo.InvariantCulture);
                object point = Point(points, pointName, profileX * 1000.0, 0.0, profileZ * 1000.0, false);
                if (i == intervals) upperTail = point;
                if (i == -intervals) lowerTail = point;
                ComHelper.Call(spline, "AddPoint", Reference(point));
            }
            Append(profile, "Upper and lower airfoil spline", spline);
            object tail = Append(profile, "Trailing edge closure", ComHelper.Call(_factory, "AddNewLinePtPt", Reference(lowerTail), Reference(upperTail)));
            outline = Append(profile, "Closed NACA 4412 profile", ComHelper.Call(_factory, "AddNewJoin", Reference(spline), Reference(tail)));
            leadingEdge = Append(profile, "Airfoil leading edge extremum", ComHelper.Call(_factory, "AddNewExtremum", Reference(spline), xDirection, 0));
        }

        private object SegmentGuide(object group, object origin, object start, WingStationSpec station, string name)
        {
            object xy = PlaneThroughPoint(group, name + " XY plane", ComHelper.GetProp(origin, "PlaneXY"), start);
            object yz = PlaneThroughPoint(group, name + " YZ plane", ComHelper.GetProp(origin, "PlaneYZ"), start);
            object xDirection = ComHelper.Call(_factory, "AddNewDirectionByCoord", 1.0, 0.0, 0.0);
            object zDirection = ComHelper.Call(_factory, "AddNewDirectionByCoord", 0.0, 0.0, 1.0);
            object xAxis = Axis(group, name + " X axis", start, xDirection);
            object zAxis = Axis(group, name + " Z axis", start, zDirection);
            object dihedral = PlaneAngle(group, name + " dihedral plane", xy, xAxis, station.dihedral_deg);
            object sweep = PlaneAngle(group, name + " sweep plane", yz, zAxis, -station.sweep_deg);
            return Intersection(group, name + " leading edge guide", dihedral, sweep);
        }

        private object Loft(object group, string name, object start, object end, object startEdge, object endEdge, object guide)
        {
            object loft = SurfaceFeatures.Loft(_factory, new[] { Reference(start), Reference(end) },
                new[] { Reference(startEdge), Reference(endEdge) }, new[] { Reference(guide) });
            return Append(group, name, loft);
        }

        private object JoinLofts(object group, IList<object> lofts)
        {
            var references = new List<object>();
            foreach (object loft in lofts)
                references.Add(Reference(loft));
            return Append(group, "Joined wing surface", SurfaceFeatures.Join(_factory, references));
        }

        private object Section(object group, string name, object outline, object leadingEdge, object twistAxis, object target, double chord, double incidence)
        {
            object scaled = Append(group, name + " chord scale",
                ComHelper.Call(_factory, "AddNewHybridScaling", Reference(outline), Reference(leadingEdge), chord / 1000.0));
            object rotated = incidence == 0.0 ? scaled : Append(group, name + " incidence",
                ComHelper.Call(_factory, "AddNewRotate", Reference(scaled), Reference(twistAxis), incidence));
            object translated = ComHelper.Call(_factory, "AddNewEmptyTranslate");
            ComHelper.SetProp(translated, "ElemToTranslate", Reference(rotated));
            ComHelper.SetProp(translated, "VectorType", 1);
            ComHelper.SetProp(translated, "FirstPoint", Reference(leadingEdge));
            ComHelper.SetProp(translated, "SecondPoint", Reference(target));
            return Append(group, name + " airfoil section", translated);
        }

        private static object AddGeometrySet(object parent, string name)
        {
            object group = ComHelper.Call(ComHelper.GetProp(parent, "HybridBodies"), "Add");
            ComHelper.SetProp(group, "Name", name);
            return group;
        }

        private object Reference(object obj)
        {
            return ComHelper.Call(_part, "CreateReferenceFromObject", obj);
        }

        private object Append(object group, string name, object shape, bool update = true)
        {
            ComHelper.Call(group, "AppendHybridShape", shape);
            ComHelper.SetProp(shape, "Name", name);
            if (update)
                ComHelper.Call(_part, "UpdateObject", shape);
            return shape;
        }

        private object Point(object group, string name, double x, double y, double z, bool update = true)
        {
            return Append(group, name, ComHelper.Call(_factory, "AddNewPointCoord", x, y, z), update);
        }

        private object Axis(object group, string name, object point, object direction)
        {
            return Append(group, name, ComHelper.Call(_factory, "AddNewLinePtDir", Reference(point), direction, -100.0, 100.0, false));
        }

        private object PlaneAngle(object group, string name, object plane, object axis, double angle)
        {
            if (angle == 0.0)
                return plane;
            return Append(group, name, ComHelper.Call(_factory, "AddNewPlaneAngle", Reference(plane), Reference(axis), angle, false));
        }

        private object PlaneThroughPoint(object group, string name, object basePlane, object point)
        {
            return Append(group, name, ComHelper.Call(_factory, "AddNewPlaneOffsetPt", basePlane, Reference(point)));
        }

        private object Intersection(object group, string name, object first, object second)
        {
            return Append(group, name, ComHelper.Call(_factory, "AddNewIntersection", Reference(first), Reference(second)));
        }

        internal static void AirfoilPoint(double station, bool upper, out double x, out double z)
        {
            const double camber = 0.04;
            const double camberStation = 0.4;
            const double thickness = 0.12;
            const double trailingEdgeHalfThickness = 0.00065;
            double sign = upper ? 1.0 : -1.0;
            if (station == 1.0)
            {
                x = 1.0;
                z = sign * trailingEdgeHalfThickness;
                return;
            }

            bool fore = station < camberStation;
            double run = fore ? camberStation : 1.0 - camberStation;
            double camberZ = camber * ((fore ? 0.0 : 1.0 - 2.0 * camberStation)
                + 2.0 * camberStation * station - station * station) / (run * run);
            double camberAngle = Math.Atan(2.0 * camber * (camberStation - station) / (run * run));
            double tailAngle = Math.Atan(-2.0 * camber / (1.0 - camberStation));
            double quartic = trailingEdgeHalfThickness / (5.0 * thickness * Math.Cos(tailAngle))
                - (0.2969 - 0.1260 - 0.3516 + 0.2843);
            double square = station * station;
            double halfThickness = 5.0 * thickness * (0.2969 * Math.Sqrt(station) - 0.1260 * station
                - 0.3516 * square + 0.2843 * square * station + quartic * square * square);
            x = station - sign * halfThickness * Math.Sin(camberAngle);
            z = camberZ + sign * halfThickness * Math.Cos(camberAngle);
        }

        internal static IList<WingStationSpec> GetValidatedStations(PartProjectSpec project, WingSurfaceSpec spec)
        {
            if (!string.Equals(spec.airfoil, "NACA4412", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("机翼曲面方案支持 NACA4412 翼型。");
            if (project.features.Count != 0 || project.machining.Count != 0)
                throw new ArgumentException("机翼曲面方案请使用独立的 wing_surface 参数。");
            if (!IsFinite(spec.root_x_mm) || !IsFinite(spec.root_y_mm) || !IsFinite(spec.root_z_mm))
                throw new ArgumentException("机翼根部坐标必须是有限数值。");

            IList<WingStationSpec> stations = spec.stations ?? new List<WingStationSpec>
            {
                new WingStationSpec { chord_mm = spec.root_chord_mm, incidence_deg = spec.root_incidence_deg },
                new WingStationSpec
                {
                    span_mm = spec.half_span_mm,
                    chord_mm = spec.tip_chord_mm,
                    incidence_deg = spec.tip_incidence_deg,
                    sweep_deg = spec.sweep_deg,
                    dihedral_deg = spec.dihedral_deg
                }
            };
            if (stations.Count < 2 || stations[0] == null || stations[0].span_mm != 0)
                throw new ArgumentException("机翼至少需要翼根和翼尖两个站位，翼根站位须从 0 mm 开始。");
            if (stations[0].sweep_deg != 0 || stations[0].dihedral_deg != 0)
                throw new ArgumentException("上反角和后掠角描述上一站到当前站的翼段；翼根站位的两个角度须为 0。");

            for (int i = 0; i < stations.Count; i++)
            {
                WingStationSpec station = stations[i];
                if (station == null || !IsFinite(station.span_mm) || !IsFinite(spec.root_y_mm + station.span_mm))
                    throw new ArgumentException("站位必须包含有限的展向距离。");
                if (i > 0 && station.span_mm <= stations[i - 1].span_mm)
                    throw new ArgumentException("机翼站位必须按展向距离严格递增排列。");
                if (!IsFinite(station.chord_mm) || station.chord_mm <= 0)
                    throw new ArgumentException("每个站位的弦长必须大于零。");
                foreach (double angle in new[] { station.sweep_deg, station.dihedral_deg, station.incidence_deg })
                {
                    if (!IsFinite(angle) || Math.Abs(angle) >= 90.0)
                        throw new ArgumentException("机翼角度必须为有限数值，绝对值小于 90°。");
                }
            }
            return stations;
        }

        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }
    }
}

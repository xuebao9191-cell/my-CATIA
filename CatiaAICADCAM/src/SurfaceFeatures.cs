using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace CatiaAICADCAM
{
    internal static class SurfaceFeatures
    {
        internal static object Loft(object factory, IList<object> sections, IList<object> closingPoints, IList<object> guides)
        {
            object loft = ComHelper.Call(factory, "AddNewLoft");
            ComHelper.SetProp(loft, "SectionCoupling", 1);
            for (int i = 0; i < sections.Count; i++)
            {
                object point = closingPoints.Count == 0 ? new DispatchWrapper(null) : closingPoints[i];
                ComHelper.Call(loft, "AddSectionToLoft", sections[i], 1, point);
            }
            foreach (object guide in guides)
                ComHelper.Call(loft, "AddGuide", guide);
            return loft;
        }

        internal static object Join(object factory, IList<object> references)
        {
            object join = ComHelper.Call(factory, "AddNewJoin", references[0], references[1]);
            for (int i = 2; i < references.Count; i++)
                ComHelper.Call(join, "AddElement", references[i]);
            ComHelper.Call(join, "SetConnex", true);
            return join;
        }
    }
}

using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Luce
{
    static class PhotoPairs
    {
        public static IEnumerable<Photo> Expand(IEnumerable<Photo> visible)
        {
            foreach (var p in visible)
            {
                yield return p;
                if (p.Partner != null) yield return p.Partner;
            }
        }

        // Only explicitly opened local files participate. Multiple candidates stay separate.
        public static List<Photo> Group(List<Photo> files)
        {
            foreach (var p in files) p.Partner = null;
            var candidates = files.Where(p => !p.IsCamera && (Rating.IsJpeg(p.Name) || Photo.IsRaw(p.Name)));
            foreach (var set in candidates.GroupBy(p => Path.ChangeExtension(p.FileName, null), PhotoLibrary.Paths))
            {
                if (set.Count() != 2) continue;
                var a = set.First();
                var b = set.Last();
                if (Photo.IsRaw(a.Name) == Photo.IsRaw(b.Name)) continue;
                a.Partner = b;
                b.Partner = a;
            }
            return files.Where(p => p == p.Jpeg).ToList();
        }
    }
}

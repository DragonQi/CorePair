using System;
using System.Linq;

namespace CorePair
{
    internal sealed partial class Settings
    {
        internal static readonly string[] LayoutNames={"Авто","RAID 0","RAID 1","RAID 5","RAID 6","RAID 10",VolumeLayout.Span,"RAID"};
        private static string ArrayKey(Volume volume) { return "Array."+volume.Identity; }
        private static string Signature(Volume v)
        {
            return string.Join(",",v.Drives.Select(d=>d.Identity).OrderBy(n=>n,StringComparer.Ordinal));
        }
        public bool HasArray(Volume v) { return v.Identity!="" && Raw(ArrayKey(v))!=""; }
        public void Associate(Volume volume,string layout,DriveSensor[] members)
        {
            if(path!=null || volume.Identity=="" || !LayoutNames.Contains(layout)) throw new ArgumentException();
            if(layout==LayoutNames[0]) {saved.Remove(ArrayKey(volume));return;}
            int min=layout=="RAID 5"?3:layout=="RAID 6"||layout=="RAID 10"?4:2;
            if(members.Length<min || layout=="RAID 10" && members.Length%2!=0)
                throw new InvalidOperationException("Проверьте число дисков для выбранного типа (минимум "+min+").");
            if(members.Any(m=>m.Identity=="" || volume.Candidates.Count(d=>d.Identity==m.Identity)!=1) ||
               members.Select(m=>m.Identity).Distinct().Count()!=members.Length)
                throw new InvalidOperationException("Нет устойчивых идентификаторов для выбранных дисков.");
            saved[ArrayKey(volume)]=layout+"|"+Signature(volume)+"|"+string.Join(",",members.Select(m=>m.Identity));
        }
        public Volume Resolve(Volume v)
        {
            if(!HasArray(v)) return v;
            var parts=Raw(ArrayKey(v)).Split('|');
            if(parts.Length!=3 || !LayoutNames.Skip(1).Contains(parts[0]) || Signature(v)!=parts[1]) return v;
            var ids=parts[2].Split(',');
            if(ids.Length<2 || ids.Distinct().Count()!=ids.Length ||
               ids.Any(id=>id=="" || v.Candidates.Count(d=>d.Identity==id)!=1)) return v;
            return v.With(parts[0],ids.Select(id=>v.Candidates.First(d=>d.Identity==id)).OrderBy(d=>d.Number).ToArray());
        }
        private void ApplyArrays(Settings before,Settings draft)
        {
            foreach(var k in before.saved.Keys.Union(draft.saved.Keys).Where(k=>k.StartsWith("Array.")))
            {
                if(draft.Raw(k)==before.Raw(k)) continue;
                if(draft.Raw(k)=="") saved.Remove(k);
                else saved[k]=draft.Raw(k);
            }
        }
    }
}

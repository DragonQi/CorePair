using System;
using System.Linq;

namespace CorePair
{
    internal sealed partial class Settings
    {
        private void MigrateHover()
        {
            // 2.3.0 used a zero delay as the off switch. Do this once, even
            // when the profile has not otherwise changed since the upgrade.
            foreach(string k in Devices.Keys)
            {
                if(Raw(k+".Hover")!="0") continue;
                if(Raw(k+".HoverEnabled")=="") saved[k+".HoverEnabled"]="0";
                saved.Remove(k+".Hover");
            }
        }

        private static string VolumeCardKey(Volume volume)
        {
            var id=volume.Identity;
            return id!=null && id.Length==32 && id.All(Uri.IsHexDigit)?"VolumeHover."+id:"";
        }
        public bool VolumeCardEnabled(Volume volume)
        {
            return Raw(VolumeCardKey(volume)).Split(',')[0]!="0";
        }
        public int VolumeDelay(Volume volume)
        {
            var record=Raw(VolumeCardKey(volume)).Split(',');
            int ms;
            return record.Length==2 && int.TryParse(record[1],out ms) &&
                Options.Allowed["Hover"].Contains(ms)?ms:0;
        }
        public int CardDelay(int id,Volume volume)
        {
            if(Get(id,"HoverEnabled")==0) return 0;
            if(id==4 && volume!=null)
            {
                if(!VolumeCardEnabled(volume)) return 0;
                int ms=VolumeDelay(volume);
                if(ms!=0) return ms;
            }
            return Get(id,"Hover");
        }
        public void SetVolumeCard(Volume volume,bool enabled,int delay)
        {
            var key=VolumeCardKey(volume);
            if(path!=null || key=="" || (delay!=0 && !Options.Allowed["Hover"].Contains(delay)))
                throw new ArgumentException("Volume card");
            if(enabled && delay==0) saved.Remove(key);
            else saved[key]=(enabled?"1,":"0,")+delay;
        }
        private void ApplyVolumeHover(Settings before,Settings draft)
        {
            foreach(var k in before.saved.Keys.Union(draft.saved.Keys).Where(k=>k.StartsWith("VolumeHover.")))
            {
                if(draft.Raw(k)==before.Raw(k)) continue;
                if(draft.Raw(k)=="") saved.Remove(k);
                else saved[k]=draft.Raw(k);
            }
        }
    }
}

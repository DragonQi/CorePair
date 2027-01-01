using System;
using System.Linq;

namespace CorePair
{
    internal enum SleepStyle { Moon, Zz, Dim }

    internal sealed partial class Settings
    {
        private void AddWireless()
        {
            // Keep the host's built-in device icons untouched. Opt in once
            // when ready to put the matching CorePair group on the panel.
            foreach(string field in new[]{"Rows","Theme","Size","IconSize","Gap","RowGap","Weight","IconGap","Font"})
            {
                saved["wireless."+field]=Enumerable.Range(0,Devices.Wireless)
                    .Select(i=>field=="Font"?FontName(i):Get(i,field).ToString())
                    .GroupBy(n=>n).OrderByDescending(group=>group.Count()).First().Key;
            }
            if(Raw("ShowWireless")=="") saved["ShowWireless"]="0";
            Edit(Devices.Wireless,"Color",3);
            var old=Raw(OrderKey).Split(',');
            if(old.Length==Devices.Wireless && Devices.Keys.Take(Devices.Wireless).All(old.Contains))
                saved[OrderKey]=string.Join(",",old)+",wireless";
            saved["Schema"]="5";
        }

        public SleepStyle SleepIndicator
        {
            get
            {
                string style=Raw("Battery.Sleep");
                return style=="Zz"?SleepStyle.Zz:style=="Dim"?SleepStyle.Dim:SleepStyle.Moon;
            }
        }
        public void SetSleepIndicator(SleepStyle style)
        {
            if(path!=null || !Enum.IsDefined(typeof(SleepStyle),style)) throw new ArgumentException("Sleep style");
            if(style==SleepStyle.Moon) saved.Remove("Battery.Sleep");
            else saved["Battery.Sleep"]=style.ToString();
        }
        public bool IncludeOffline {get{return Raw("Battery.Offline")=="1";}}
        public void SetIncludeOffline(bool keep)
        {
            if(path!=null) throw new InvalidOperationException();
            if(keep) saved["Battery.Offline"]="1";
            else saved.Remove("Battery.Offline");
        }
        private static string DeviceSetting(BatteryDevice d)
        {
            return d!=null && d.Id.Length==32 && d.Id.All(Uri.IsHexDigit)?"Battery."+d.Id:"";
        }
        public bool BatterySelected(BatteryDevice d) {return Raw(DeviceSetting(d)).Split(',')[0]!="0";}
        internal int HiddenDevices
        {
            get {return saved.Count(p=>p.Key.StartsWith("Battery.",StringComparison.Ordinal) &&
                p.Key.Length==40 && p.Value.StartsWith("0,",StringComparison.Ordinal));}
        }
        public bool BatteryCard(BatteryDevice d)
        {
            var fields=Raw(DeviceSetting(d)).Split(',');
            return fields.Length<2 || fields[1]!="0";
        }
        public int BatteryDelay(BatteryDevice d)
        {
            var fields=Raw(DeviceSetting(d)).Split(',');
            int ms;
            return fields.Length==3 && int.TryParse(fields[2],out ms) && Options.Allowed["Hover"].Contains(ms)?ms:0;
        }
        public int DeviceDelay(BatteryDevice d)
        {
            if(!BatteryCard(d) || Get(Devices.Wireless,"HoverEnabled")==0) return 0;
            int ms=BatteryDelay(d);
            return ms>0 ? ms : Get(Devices.Wireless,"Hover");
        }
        public void EditBattery(BatteryDevice d,bool selected,bool hover,int delay)
        {
            string key=DeviceSetting(d);
            if(path!=null || key=="" || (delay!=0 && !Options.Allowed["Hover"].Contains(delay)))
                throw new ArgumentException("Battery choice");
            if(selected && hover && delay==0) saved.Remove(key);
            else saved[key]=(selected?"1,":"0,")+(hover?"1,":"0,")+delay;
        }
        public BatteryDevice[] PanelDevices(BatteryDevice[] detected)
        {
            if(detected==null) return new BatteryDevice[0];
            bool offline=IncludeOffline;
            return detected.Where(d=>(d.Connected || offline) && BatterySelected(d)).Take(BatteryData.Limit).ToArray();
        }
        private void ApplyWireless(Settings before,Settings draft)
        {
            foreach(var k in before.saved.Keys.Union(draft.saved.Keys).Where(k=>k.StartsWith("Battery.")))
            {
                if(draft.Raw(k)==before.Raw(k)) continue;
                if(draft.Raw(k)=="") saved.Remove(k);
                else saved[k]=draft.Raw(k);
            }
        }
    }
}

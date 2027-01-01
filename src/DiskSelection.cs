using System;
using System.Collections.Generic;
using System.Linq;

namespace CorePair
{
    internal sealed partial class Settings
    {
        private const string SelectionKey="PanelVolumes";
        public bool AllVolumes { get {return Raw(SelectionKey)=="";} }

        // The letter is only a human-readable hint for a missing volume.
        // Match solely on the fingerprint of the volume GUID, never on a disk
        // number, device association, mount letter or checkbox ordinal.
        internal Dictionary<string,string> PickedVolumes()
        {
            var selection=new Dictionary<string,string>(StringComparer.Ordinal);
            foreach(string record in Raw(SelectionKey).Split(','))
            {
                var fields=record.Split('@');
                if(fields.Length==2 && fields[0].Length==32 && fields[0].All(Uri.IsHexDigit) &&
                   fields[1].Length==2 && fields[1][1]==':' && fields[1][0]>='A' && fields[1][0]<='Z')
                    selection[fields[0]]=fields[1];
            }
            return selection;
        }
        public Volume[] PanelVolumes(Volume[] available)
        {
            if(available==null) return new Volume[0];
            if(AllVolumes) return available;
            var ids=PickedVolumes();
            return available.Where(v=>ids.ContainsKey(v.Identity)).ToArray();
        }
        public void SelectAllVolumes()
        {
            if(path!=null) throw new InvalidOperationException();
            saved.Remove(SelectionKey);
        }
        public bool ToggleVolume(string identity,bool include,Volume[] available)
        {
            if(path!=null || identity=="" || available==null) return false;
            var picked=PickedVolumes();
            foreach(var v in available)
            {
                if(v.Identity=="") continue;
                if(AllVolumes || picked.ContainsKey(v.Identity) || (include && v.Identity==identity))
                    picked[v.Identity]=v.Letter;
            }
            if(!include) picked.Remove(identity);
            if(picked.Count==0) return false;
            saved[SelectionKey]=string.Join(",",picked.OrderBy(p=>p.Key).Select(p=>p.Key+"@"+p.Value));
            return true;
        }
        private void ApplySelection(Settings before,Settings draft)
        {
            if(draft.Raw(SelectionKey)==before.Raw(SelectionKey)) return;
            if(draft.AllVolumes) SelectAllVolumes();
            else saved[SelectionKey]=draft.Raw(SelectionKey);
        }
    }
}

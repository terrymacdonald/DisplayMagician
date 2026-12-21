using System;
using System.Windows.Forms;
using DisplayMagicianShared;

namespace DisplayMagician.UIForms
{
    public sealed class AudioProfileListBox : ListBox
    {
        private bool _refreshingLabels;
        private bool _modified;

        internal AudioProfileItem InUseProfile { get; private set; }

        internal void RefreshInUseProfile(bool allowModified = false)
        {
            bool modified = false;
            AudioProfileItem profile = Items.Count == 0 ? null : AudioProfileRepository.FindMatchingCurrentAudioProfile(allowModified, out modified);
            if (ReferenceEquals(InUseProfile, profile) && _modified == modified)
                return;

            InUseProfile = profile;
            _modified = modified;
            int selectedIndex = SelectedIndex;
            int topIndex = TopIndex;
            _refreshingLabels = true;
            BeginUpdate();
            try
            {
                RefreshItems();
                SelectedIndex = selectedIndex;
                if (Items.Count > 0)
                    TopIndex = topIndex;
            }
            finally
            {
                EndUpdate();
                _refreshingLabels = false;
            }
        }

        protected override void OnFormat(ListControlConvertEventArgs e)
        {
            base.OnFormat(e);
            if (e.ListItem is AudioProfileItem profile)
            {
                e.Value = profile.Name;
                if (ReferenceEquals(profile, InUseProfile))
                    e.Value = _modified ? $"{profile.Name} (In Use \u2013 Modified)" : $"{profile.Name} (In Use)";
            }
        }

        protected override void OnSelectedIndexChanged(EventArgs e)
        {
            if (!_refreshingLabels)
                base.OnSelectedIndexChanged(e);
        }
    }
}

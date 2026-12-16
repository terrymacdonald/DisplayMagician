using System;
using System.Windows.Forms;
using DisplayMagicianShared;

namespace DisplayMagician.UIForms
{
    public sealed class AudioProfileListBox : ListBox
    {
        private bool _refreshingLabels;

        internal AudioProfileItem InUseProfile { get; private set; }

        internal void RefreshInUseProfile()
        {
            AudioProfileItem profile = Items.Count == 0 ? null : AudioProfileRepository.FindMatchingCurrentAudioProfile();
            if (ReferenceEquals(InUseProfile, profile))
                return;

            InUseProfile = profile;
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
                e.Value = ReferenceEquals(profile, InUseProfile) ? $"{profile.Name} (In Use)" : profile.Name;
        }

        protected override void OnSelectedIndexChanged(EventArgs e)
        {
            if (!_refreshingLabels)
                base.OnSelectedIndexChanged(e);
        }
    }
}
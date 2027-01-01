using System;
using System.Drawing;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// Takes pictures from a video's thread to a control's. One that comes while the control is busy takes
    /// the place of the one that waits, or whole pictures would pile up: a second of video is 240 MB.
    /// </summary>
    public sealed class NewestPicture
    {
        private readonly Control control;
        private readonly Action<Bitmap> show;
        private readonly object waiting = new object();
        private Bitmap picture;
        private bool asked;

        public NewestPicture(Control control, Action<Bitmap> show)
        {
            this.control = control;
            this.show = show;
        }

        /// <summary>
        /// Shows the picture on the control's thread, or calls with null when the video has ended.
        /// </summary>
        public void Show(Bitmap newest)
        {
            lock (waiting)
            {
                picture?.Dispose();
                picture = newest;
                if (asked)
                    return;
                asked = true;
            }

            if (control.InvokeRequired)
                control.BeginInvoke(new Action(Take));
            else
                Take();
        }

        private void Take()
        {
            Bitmap newest;
            lock (waiting)
            {
                newest = picture;
                picture = null;
                asked = false;
            }

            show(newest);
        }
    }
}

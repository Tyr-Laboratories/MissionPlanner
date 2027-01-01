using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Data;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    public partial class Status : UserControl
    {
        private readonly System.Windows.Forms.Timer _hidetimer;
        private double _percent = 50;
        public double Percent
        {
            get { return _percent;}
            set
            {
                if (value < 0 || value > 100)
                    return;

                _percent = value;
                this.BeginInvoke((Action) delegate
                {
                    this.Visible = true;
                    _hidetimer.Stop();
                    _hidetimer.Start();
                });
                this.Invalidate();
            }
        }
        public Status()
        {
            InitializeComponent();

            CreateHandle();

            Visible = false;

            // a timer of the form's thread, which ends with this control
            components = new Container();
            _hidetimer = new System.Windows.Forms.Timer(components) {Interval = 10000};
            _hidetimer.Tick += (sender, e) =>
            {
                _hidetimer.Stop();
                this.Visible = false;
            };
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x00000020; // WS_EX_TRANSPARENT
                return cp;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (_percent > 100)
                _percent = 50;

            try
            {
                e.Graphics.FillRectangle(Brushes.Green, 0, 0, (float) (Width * (_percent / 100.0)), Height);
            }
            catch (OverflowException)
            {

            }
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            
        }
    }
}

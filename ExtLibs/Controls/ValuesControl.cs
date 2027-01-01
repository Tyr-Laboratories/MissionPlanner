using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Data;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
   public partial class ValuesControl : MyUserControl, IDynamicParameterControl
   {
      #region Properties

       public event EventValueChanged ValueChanged;

      public string LabelText { get { return myLabel1.Text; } set { myLabel1.Text = value; } }
      public string DescriptionText
      {
          get { return label1.Text; }
          set
          {
              label1.Text = value;
              // a long one gets the lines that it needs
              int needed = TextRenderer.MeasureText(value, label1.Font, new Size(label1.Width, 0), TextFormatFlags.WordBreak).Height;
              if (needed > label1.Height)
              {
                  this.Height += needed - label1.Height;
                  // it is hidden until the first paint, and what is hidden does not move by itself
                  comboBox1.Top = label1.Bottom + 3;
              }
          }
      }
      public ComboBox ComboBoxControl { get { return comboBox1; } set { comboBox1 = value; } }

      #region Interface Properties

      public string Value
      {
          get { return comboBox1.SelectedValue.ToString(); }
          set
          {
              comboBox1.SelectedValue = value;
              if (ValueChanged != null)
                  ValueChanged(this,Name, Value);
          }
      }

      #endregion

      #endregion

      #region Constructor

      public ValuesControl()
      {
         InitializeComponent();
      }

      #endregion

      protected override void OnPaint(PaintEventArgs e)
      {
          if (e.ClipRectangle.IsEmpty)
              return;
          // this is to improve first render time when not onscreen.
          if (!ComboBoxControl.Visible)
              ComboBoxControl.Visible = true;
          base.OnPaint(e);
      }

      private void comboBox1_SelectedIndexChanged(object sender, EventArgs e)
      {
          if (ValueChanged != null)
              ValueChanged(this,Name, Value);
      }

      public void DeAttachEvents()
      {
          Delegate[] subscribers = ValueChanged.GetInvocationList();
          for (int i = 0; i < subscribers.Length; i++)
          {
              ValueChanged -= subscribers[i] as EventValueChanged;
          }
      }
   }
}

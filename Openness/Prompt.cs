using System;
using System.Drawing;
using System.Windows.Forms;

namespace TiaOpennessExporterWinForms
{
    /// <summary>
    /// Semplice InputBox per WinForms (evita dipendenza da Microsoft.VisualBasic).
    /// </summary>
    internal static class Prompt
    {
        public static string ShowDialog(string label, string title, string defaultValue = "")
        {
            return ShowDialog(null, title, label, defaultValue);
        }

        public static string ShowDialog(IWin32Window owner, string title, string label, string defaultValue = "")
        {
            using (var form = new Form())
            using (var lbl = new Label())
            using (var txt = new TextBox())
            using (var ok = new Button())
            using (var cancel = new Button())
            {
                form.Text = title ?? "Input";
                form.FormBorderStyle = FormBorderStyle.FixedDialog;
                form.StartPosition = FormStartPosition.CenterParent;
                form.ClientSize = new Size(620, 140);
                form.MinimizeBox = false;
                form.MaximizeBox = false;
                form.ShowInTaskbar = false;

                lbl.AutoSize = false;
                lbl.Text = label ?? "";
                lbl.Location = new Point(12, 12);
                lbl.Size = new Size(596, 38);

                txt.Location = new Point(12, 54);
                txt.Size = new Size(596, 24);
                txt.Text = defaultValue ?? "";

                ok.Text = "OK";
                ok.DialogResult = DialogResult.OK;
                ok.Location = new Point(432, 92);
                ok.Size = new Size(84, 30);

                cancel.Text = "Cancel";
                cancel.DialogResult = DialogResult.Cancel;
                cancel.Location = new Point(524, 92);
                cancel.Size = new Size(84, 30);

                form.Controls.AddRange(new Control[] { lbl, txt, ok, cancel });
                form.AcceptButton = ok;
                form.CancelButton = cancel;

                return form.ShowDialog(owner) == DialogResult.OK ? txt.Text : null;
            }
        }
    }
}
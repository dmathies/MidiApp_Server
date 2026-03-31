using System;
using System.Windows;

namespace MidiApp
{
    public partial class LogWindow : AdonisUI.Controls.AdonisWindow
    {
        public LogWindow()
        {
            InitializeComponent();
        }

        protected override void OnClosed(EventArgs e)
        {
            // don't clear the textbox so logs persist between open/close
            base.OnClosed(e);
        }

        public void AppendLine(string line)
        {
            // preserve existing text when window is closed and reopened
            if (LogTextBox.Text.Length > 0)
            {
                LogTextBox.AppendText(line + "\r\n");
            }
            else
            {
                LogTextBox.Text = line + "\r\n";
            }
            LogTextBox.ScrollToEnd();
        }

        public void AppendLineSafe(string line)
        {
            if (Dispatcher.CheckAccess())
            {
                AppendLine(line);
            }
            else
            {
                Dispatcher.BeginInvoke(new Action(() => AppendLine(line)));
            }
        }

        public string GetText()
        {
            return LogTextBox.Text;
        }

        public void SetTextSafe(string text)
        {
            if (Dispatcher.CheckAccess())
            {
                LogTextBox.Text = text;
                LogTextBox.ScrollToEnd();
            }
            else
            {
                Dispatcher.BeginInvoke(new Action(() => { LogTextBox.Text = text; LogTextBox.ScrollToEnd(); }));
            }
        }
    }
}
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

        private void Window_Loaded(object sender, EventArgs e)
        {
            try
            {
                this.Dispatcher.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        if (this.Owner != null)
                        {
                            double left = this.Owner.Left + (this.Owner.Width - this.ActualWidth) / 2;
                            double top = this.Owner.Top + (this.Owner.Height - this.ActualHeight) / 2;

                            var screen = System.Windows.SystemParameters.WorkArea;
                            if (left < screen.Left) left = screen.Left;
                            if (top < screen.Top) top = screen.Top;
                            if (left + this.ActualWidth > screen.Right) left = screen.Right - this.ActualWidth;
                            if (top + this.ActualHeight > screen.Bottom) top = screen.Bottom - this.ActualHeight;

                            this.Left = left;
                            this.Top = top;
                        }
                        else
                        {
                            this.WindowStartupLocation = WindowStartupLocation.CenterScreen;
                        }
                    }
                    catch { }
                }), System.Windows.Threading.DispatcherPriority.Render);
            }
            catch { }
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

        private void Button_Click(object sender, RoutedEventArgs e)
        {

            // Clear the log in a thread-safe manner
            SetTextSafe(string.Empty);

            // Also clear MainWindow's in-memory log buffer if owner is MainWindow
            try
            {
                if (this.Owner is MainWindow mw)
                {
                    mw.Dispatcher.BeginInvoke(new Action(() => mw.ClearLogs()));
                }
            }
            catch { }
        }
    }
}
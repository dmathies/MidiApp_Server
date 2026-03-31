using System;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace MidiApp
{
    public partial class Ipv4TextBox : UserControl
    {
        private static readonly Regex DigitsOnly = new Regex(@"^\d+$");
        private bool _updatingInternally;

        public Ipv4TextBox()
        {
            InitializeComponent();
        }

        public static readonly DependencyProperty AddressProperty =
            DependencyProperty.Register(
                nameof(Address),
                typeof(string),
                typeof(Ipv4TextBox),
                new FrameworkPropertyMetadata(
                    string.Empty,
                    FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
                    OnAddressChanged));

        public string Address
        {
            get => (string)GetValue(AddressProperty);
            set => SetValue(AddressProperty, value);
        }

        private static void OnAddressChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var control = (Ipv4TextBox)d;

            if (control._updatingInternally)
                return;

            var newValue = e.NewValue as string ?? string.Empty;
            control.SetAddressToBoxes(newValue);
        }

        private void SetAddressToBoxes(string address)
        {
            if (string.IsNullOrWhiteSpace(address))
            {
                Part1.Text = "";
                Part2.Text = "";
                Part3.Text = "";
                Part4.Text = "";
                return;
            }

            if (IPAddress.TryParse(address, out var ip) && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
            {
                var parts = ip.ToString().Split('.');
                if (parts.Length == 4)
                {
                    // mark internal update to avoid TextChanged auto-advance
                    _updatingInternally = true;
                    try
                    {
                        Part1.Text = parts[0];
                        Part2.Text = parts[1];
                        Part3.Text = parts[2];
                        Part4.Text = parts[3];
                    }
                    finally
                    {
                        _updatingInternally = false;
                    }

                    // update Address property from the boxes and then focus the first part
                    UpdateAddressFromBoxes();
                    Part1.Focus();
                    Part1.SelectAll();
                }
            }
        }

        private void UpdateAddressFromBoxes()
        {
            if (_updatingInternally)
                return;

            var text = $"{Part1.Text}.{Part2.Text}.{Part3.Text}.{Part4.Text}";

            _updatingInternally = true;
            try
            {
                if (IsCompleteAndValid())
                {
                    Address = text;
                }
                else
                {
                    Address = text;
                }
            }
            finally
            {
                _updatingInternally = false;
            }
        }

        private bool IsCompleteAndValid()
        {
            return IsValidOctet(Part1.Text)
                && IsValidOctet(Part2.Text)
                && IsValidOctet(Part3.Text)
                && IsValidOctet(Part4.Text);
        }

        private static bool IsValidOctet(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return false;

            if (!int.TryParse(text, out int value))
                return false;

            return value >= 0 && value <= 255;
        }

        private void Part_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            var tb = sender as TextBox;
            if (tb == null)
            {
                e.Handled = true;
                return;
            }

            if (!DigitsOnly.IsMatch(e.Text))
            {
                e.Handled = true;
                return;
            }

            string proposed = GetProposedText(tb, e.Text);

            if (proposed.Length > 3)
            {
                e.Handled = true;
                return;
            }

            if (proposed.Length > 0 && int.TryParse(proposed, out int value))
            {
                if (value > 255)
                {
                    e.Handled = true;
                    return;
                }
            }
            else
            {
                e.Handled = true;
            }
        }

        private void Part_TextChanged(object sender, TextChangedEventArgs e)
        {
            var tb = sender as TextBox;
            if (tb == null)
                return;

            // If we're updating boxes programmatically, don't perform user-focused behavior
            if (_updatingInternally)
                return;

            // Clamp anything odd that slipped through
            if (!string.IsNullOrEmpty(tb.Text))
            {
                if (!int.TryParse(tb.Text, out int value))
                {
                    tb.Text = "";
                    return;
                }

                if (value > 255)
                {
                    tb.Text = "255";
                    tb.SelectionStart = tb.Text.Length;
                }
            }

            UpdateAddressFromBoxes();

            // Auto-advance when 3 digits entered
            if (tb.Text.Length == 3)
            {
                MoveToNext(tb);
            }
        }

        private void Part_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            var tb = sender as TextBox;
            if (tb == null)
                return;

            if (e.Key == Key.OemPeriod || e.Key == Key.Decimal)
            {
                e.Handled = true;
                MoveToNext(tb);
                return;
            }

            if (e.Key == Key.Space)
            {
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Back)
            {
                if (tb.SelectionLength == 0 && tb.SelectionStart == 0 && string.IsNullOrEmpty(tb.Text))
                {
                    e.Handled = true;
                    MoveToPrevious(tb, placeCaretAtEnd: true);
                }
                return;
            }

            if (e.Key == Key.Left)
            {
                if (tb.SelectionLength == 0 && tb.SelectionStart == 0)
                {
                    e.Handled = true;
                    MoveToPrevious(tb, placeCaretAtEnd: true);
                }
                return;
            }

            if (e.Key == Key.Right)
            {
                if (tb.SelectionLength == 0 && tb.SelectionStart == tb.Text.Length)
                {
                    e.Handled = true;
                    MoveToNext(tb);
                }
                return;
            }

            if (e.Key == Key.V && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                return;
            }
        }

        private void Part_Pasting(object sender, DataObjectPastingEventArgs e)
        {
            if (!e.DataObject.GetDataPresent(DataFormats.Text))
            {
                e.CancelCommand();
                return;
            }

            string pasted = (e.DataObject.GetData(DataFormats.Text) as string ?? "").Trim();

            if (TryApplyFullAddress(pasted))
            {
                e.CancelCommand();
                return;
            }

            var tb = sender as TextBox;
            if (tb == null)
            {
                e.CancelCommand();
                return;
            }

            if (!DigitsOnly.IsMatch(pasted))
            {
                e.CancelCommand();
                return;
            }

            string proposed = GetProposedText(tb, pasted);
            if (proposed.Length > 3 || !int.TryParse(proposed, out int value) || value > 255)
            {
                e.CancelCommand();
            }
        }

        private bool TryApplyFullAddress(string text)
        {
            if (!IPAddress.TryParse(text, out var ip))
                return false;

            if (ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
                return false;

            var parts = ip.ToString().Split('.');
            if (parts.Length != 4)
                return false;

            Part1.Text = parts[0];
            Part2.Text = parts[1];
            Part3.Text = parts[2];
            Part4.Text = parts[3];

            Part4.Focus();
            Part4.SelectionStart = Part4.Text.Length;

            UpdateAddressFromBoxes();
            return true;
        }

        private static string GetProposedText(TextBox tb, string newText)
        {
            string oldText = tb.Text ?? "";
            int selectionStart = tb.SelectionStart;
            int selectionLength = tb.SelectionLength;

            return oldText.Remove(selectionStart, selectionLength)
                          .Insert(selectionStart, newText);
        }

        private void MoveToNext(TextBox current)
        {
            var boxes = GetBoxes();
            int index = Array.IndexOf(boxes, current);

            if (index >= 0 && index < boxes.Length - 1)
            {
                var next = boxes[index + 1];
                next.Focus();
                next.SelectAll();
            }
        }

        private void MoveToPrevious(TextBox current, bool placeCaretAtEnd)
        {
            var boxes = GetBoxes();
            int index = Array.IndexOf(boxes, current);

            if (index > 0)
            {
                var prev = boxes[index - 1];
                prev.Focus();

                if (placeCaretAtEnd)
                {
                    prev.SelectionStart = prev.Text.Length;
                    prev.SelectionLength = 0;
                }
                else
                {
                    prev.SelectAll();
                }
            }
        }

        private TextBox[] GetBoxes()
        {
            return new[] { Part1, Part2, Part3, Part4 };
        }
    }
}
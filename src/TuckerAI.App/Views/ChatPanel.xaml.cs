using System.Collections.ObjectModel;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using TuckerAI.Core;

namespace TuckerAI.App.Views;

public sealed class ChatMessage
{
    public string Sender { get; set; } = "";
    public string Text { get; set; } = "";
    public Microsoft.UI.Xaml.Media.Brush Bubble => IsUser
        ? new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, 0xB0, 0x1E, 0x28))
        : new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, 0x26, 0x2B, 0x34));
    public HorizontalAlignment Align => IsUser ? HorizontalAlignment.Right : HorizontalAlignment.Left;
    public bool IsUser { get; set; }
}

public sealed partial class ChatPanel : UserControl
{
    private readonly ObservableCollection<ChatMessage> _messages = new();

    private readonly DispatcherQueue _dispatcher;

    public ChatPanel()
    {
        InitializeComponent();
        _dispatcher = DispatcherQueue.GetForCurrentThread();
        Messages.ItemsSource = _messages;
        Loaded += (_, _) =>
        {
            ModeText.Text = Services.Brain.ActiveMode +
                (Services.Brain.OllamaAvailable ? "" : " - install Ollama locally for full conversational AI (Settings)");
            if (_messages.Count == 0)
                Add("Tucker", "Hey! I'm Tucker. I can explain statistics, injuries, predictions and simulations - and I never place bets. What are you curious about?", false);
        };
    }

    private void Add(string sender, string text, bool isUser)
    {
        var m = new ChatMessage { Sender = sender, Text = text, IsUser = isUser };
        _messages.Add(m);
        Messages.ScrollIntoView(m);
    }

    private void Ask(string question)
    {
        if (string.IsNullOrWhiteSpace(question)) return;
        Add("You", question, true);
        var thinking = new ChatMessage { Sender = "Tucker", Text = "Thinking...", IsUser = false };
        _messages.Add(thinking);
        Messages.ScrollIntoView(thinking);
        SendButton.IsEnabled = false;

        var localDispatcher = _dispatcher;
        _ = Task.Run(async () =>
        {
            string answer;
            try
            {
                answer = await Services.Brain.AnswerAsync(question).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(answer))
                    answer = "I couldn't produce an answer just now. If a source was offline, try again - or check Settings for the local model setup.";
            }
            catch (Exception ex)
            {
                answer = $"Something went wrong: {ex.Message}";
            }
            localDispatcher.TryEnqueue(() =>
            {
                thinking.Text = answer;
                SendButton.IsEnabled = true;
                Messages.ScrollIntoView(thinking);
            });
        });
    }

    private void Send_Click(object sender, RoutedEventArgs e) => Ask(InputBox.Text.Trim());

    private void InputBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Enter)
        {
            Ask(InputBox.Text.Trim());
            InputBox.Text = "";
        }
    }

    private void Suggestion_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Content is string s) Ask(s);
    }
}

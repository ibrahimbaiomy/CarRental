using BlazorKit.Feedback;

namespace CarRental.Web.Tests.Ui;

/// <summary>BlazorKit toasts: stack, one copy per text, close, hide by themselves.</summary>
public class ToastServiceTests
{
    [Fact]
    public void Toasts_stack_and_the_same_text_is_shown_once()
    {
        using var toasts = new ToastService();
        var changes = 0;
        toasts.Changed += () => changes++;

        toasts.Show("Saved.");
        toasts.Show("Booking confirmed.");
        toasts.Show("Saved.");
        toasts.Show("   ");

        Assert.Equal(["Saved.", "Booking confirmed."], toasts.Items.Select(t => t.Text));
        Assert.Equal(3, changes);
    }

    [Fact]
    public void Close_removes_one()
    {
        using var toasts = new ToastService();
        toasts.Show("A");
        toasts.Show("B");

        toasts.Dismiss(toasts.Items[0].Id);
        toasts.Dismiss(Guid.NewGuid()); // unknown: nothing

        Assert.Equal(["B"], toasts.Items.Select(t => t.Text));
    }

    [Fact]
    public async Task A_toast_hides_by_itself()
    {
        using var toasts = new ToastService { Duration = TimeSpan.FromMilliseconds(50) };
        var gone = new TaskCompletionSource();
        toasts.Changed += () =>
        {
            if (toasts.Items.Count == 0)
            {
                gone.TrySetResult();
            }
        };

        toasts.Show("Saved.");
        Assert.Single(toasts.Items);
        await gone.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Empty(toasts.Items);
    }

    [Fact]
    public void The_default_stays_about_three_seconds() =>
        Assert.Equal(TimeSpan.FromSeconds(3), new ToastService().Duration);
}

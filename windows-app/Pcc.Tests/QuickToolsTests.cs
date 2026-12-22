using System;
using Pcc.Core.Island;
using Xunit;

namespace Pcc.Tests;

public class QuickToolsTests
{
    [Theory]
    [InlineData("18% of 2400", 432)]
    [InlineData("2400 + 18%", 2832)]
    [InlineData("2400 - 10%", 2160)]
    [InlineData("15% off 1000", 850)]
    [InlineData("12*(3+4)", 84)]
    [InlineData("2^10", 1024)]
    [InlineData("1,200 / 3", 400)]
    [InlineData("sqrt 81", 9)]
    [InlineData("what is 7 x 6", 42)]
    [InlineData("10 - 2 - 3", 5)]
    [InlineData("-3 + 5", 2)]
    public void Sums(string text, double expected) => Assert.Equal(expected, QuickMath.Eval(text)!.Value, 6);

    [Theory]
    [InlineData("hello")]
    [InlineData("42")]
    [InlineData("")]
    [InlineData("call Andy")]
    [InlineData("(1+2")]
    public void NotSums(string text) => Assert.Null(QuickMath.Eval(text));

    [Fact]
    public void Currency()
    {
        Assert.Equal((100.0, "USD", "INR"), QuickMath.Currency("100 usd to inr"));
        Assert.Equal((50.0, "EUR", "GBP"), QuickMath.Currency("50 EUR in gbp"));
        Assert.Null(QuickMath.Currency("100 to inr"));
    }

    [Fact]
    public void Format()
    {
        Assert.Equal("2,832", QuickMath.Format(2832));
        Assert.Equal("3.1416", QuickMath.Format(Math.PI));
        Assert.Equal("0.333333", QuickMath.Format(1.0 / 3));
    }

    static readonly DateTime Now = new(2026, 12, 9, 15, 0, 0);   // Wednesday, 3 pm

    [Theory]
    [InlineData("remind me to call Andy in 20 min", "Call Andy", "2026-12-09 15:20")]
    [InlineData("stretch in 1h", "Stretch", "2026-12-09 16:00")]
    [InlineData("drink water in 1 hour 30 minutes", "Drink water", "2026-12-09 16:30")]
    [InlineData("submit the assignment at 6pm", "Submit the assignment", "2026-12-09 18:00")]
    [InlineData("at 18:30 call home", "Call home", "2026-12-09 18:30")]
    [InlineData("tomorrow at 9 gym", "Gym", "2026-12-10 09:00")]
    [InlineData("tomorrow standup with Champ", "Standup with Champ", "2026-12-10 09:00")]
    [InlineData("call Godfather at 5", "Call Godfather", "2026-12-09 17:00")]
    [InlineData("breakfast at 8am", "Breakfast", "2026-12-10 08:00")]
    [InlineData("remind me in 10 minutes", "Your reminder", "2026-12-09 15:10")]
    public void Reminders(string text, string what, string when)
    {
        var r = PlainReminder.Parse(text, Now);
        Assert.NotNull(r);
        Assert.Equal(what, r!.Text);
        Assert.Equal(when, r.At.ToString("yyyy-MM-dd HH:mm"));
    }

    [Fact]
    public void NoTimeNoReminder() => Assert.Null(PlainReminder.Parse("call Daddy Dom", Now));

    [Fact]
    public void WhenText()
    {
        Assert.Equal("in 20 min", PlainReminder.When(Now.AddMinutes(20), Now));
        Assert.Equal("at 6:00 pm", PlainReminder.When(Now.Date.AddHours(18), Now));
        Assert.Equal("tomorrow at 9:00 am", PlainReminder.When(Now.Date.AddDays(1).AddHours(9), Now));
    }
}

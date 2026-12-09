using Mining.Reader.Panel.Shape;
using Xunit;

namespace Mining.Reader.Tests;

public class ShareRepairTests
{
    // A numeral's likenesses to 0-9: the named digit on top, each rival at the given likeness.
    private static float[] Look(int top, params (int Digit, float Likeness)[] rivals)
    {
        var l = new float[10];
        Array.Fill(l, 0.3f);
        l[top] = 0.90f;
        foreach (var (d, v) in rivals) l[d] = v;
        return l;
    }

    private static List<float[]> Figure(string text, params (int Index, int Digit, float Likeness)[] rivals)
    {
        var digits = text.Where(char.IsAsciiDigit).Select(c => c - '0').ToList();
        return digits.Select((d, i) => Look(d, rivals.Where(r => r.Index == i).Select(r => (r.Digit, r.Likeness)).ToArray())).ToList();
    }

    [Fact]
    public void Shares_that_already_sum_to_100_are_left_alone()
    {
        var fix = ShareRepair.Repair(["11.66%", "34.31%", "54.01%"], [Figure("11.66%"), Figure("34.31%"), Figure("54.01%")]);
        Assert.Null(fix);
    }

    [Fact]
    public void Two_zeros_that_are_sixes_are_found_by_the_sum()
    {
        // 11.00 + 34.31 + 54.01 = 99.32: the last two numerals of the first share are 6s that read as 0 (a 6 is the close rival)
        var fix = ShareRepair.Repair(["11.00%", "34.31%", "54.01%"],
            [Figure("11.00%", (2, 6, 0.86f), (3, 6, 0.85f)), Figure("34.31%"), Figure("54.01%")]);
        Assert.Equal([11.66, 34.31, 54.01], fix);
    }

    [Fact]
    public void An_eight_that_reads_as_a_zero_in_the_leading_place_is_found_by_the_sum()
    {
        // 0.02 + 49.12 + 42.85 = 92.0; the first share is 8.02
        var fix = ShareRepair.Repair(["0.02%", "49.12%", "42.85%"],
            [Figure("0.02%", (0, 8, 0.87f)), Figure("49.12%"), Figure("42.85%")]);
        Assert.Equal([8.02, 49.12, 42.85], fix);
    }

    [Fact]
    public void Nothing_is_changed_when_no_numeral_has_a_close_rival()
    {
        var fix = ShareRepair.Repair(["11.00%", "34.31%", "54.01%"], [Figure("11.00%"), Figure("34.31%"), Figure("54.01%")]);
        Assert.Null(fix);
    }

    [Fact]
    public void Nothing_is_changed_when_two_different_fixes_fit_equally_well()
    {
        // 21.00 + 78.00 = 99.00: the first share's units 1 -> 2 and the second's 8 -> 9 each make 100, equally likely
        var fix = ShareRepair.Repair(["21.00%", "78.00%"], [Figure("21.00%", (1, 2, 0.86f)), Figure("78.00%", (1, 9, 0.86f))]);
        Assert.Null(fix);
    }

    [Fact]
    public void A_rival_that_is_far_behind_is_not_tried()
    {
        // the sum would be right with a 6 for the 0, but the 6 is nowhere near as likely
        var fix = ShareRepair.Repair(["11.00%", "34.31%", "54.01%"],
            [Figure("11.00%", (2, 6, 0.55f), (3, 6, 0.55f)), Figure("34.31%"), Figure("54.01%")]);
        Assert.Null(fix);
    }
}

using Mining.Core.Health;
using Mining.Core.Reading;
using Mining.Reader.Ping;
using Mining.Reader.Templates;

namespace Mining.Reader.Tests;

/// <summary>
/// The template ping reader on synthetic frames (pixel-art glyphs, not the game font). Templates
/// are harvested from a synthetic training tag "1,234,567,890" with the same harvester the real
/// ones use; tests that need a held-out digit leave it out of the set.
/// </summary>
public class TemplatePingReaderTests
{
    private const string TrainingText = "1,234,567,890";

    private static (TemplateSet Digits, TemplateSet Icons) Train(params char[] heldOut)
    {
        var t = new SyntheticTags();
        var box = t.AddTag(10, 10, TrainingText);
        var digits = new TemplateSet();
        foreach (var g in TemplateHarvester.HarvestText(t.Frame, box, TrainingText))
            if (!heldOut.Contains(g.Name[0]))
                digits.Add(g);
        var icons = new TemplateSet();
        icons.Add(TemplateHarvester.HarvestIcon(t.Frame, box, "rock"));
        return (digits, icons);
    }

    private static TemplatePingReader Reader(ReaderHealth? health = null, params char[] heldOut)
    {
        var (digits, icons) = Train(heldOut);
        return new TemplatePingReader(digits, icons, health);
    }

    /// <summary>
    /// Final review I1: the harvested set without 9, plus a stand-in "font 9" made from the harvested 8 with pixels flipped
    /// until a real 8 leads it by a margin between <see cref="TemplatePingReader.AmbiguityMargin"/> and
    /// <see cref="TemplatePingReader.FontOnlyRunnerUpMargin"/>: as a real 9 could lead its font 9 when read as a harvested 8.
    /// </summary>
    private static (TemplateSet Digits, TemplateSet Icons, double Lead) WithCloseFontNine()
    {
        var (digits, icons) = Train('9');
        var eight = digits.Templates.First(t => t.Name == "8").Pixels;
        var target = (TemplatePingReader.AmbiguityMargin + TemplatePingReader.FontOnlyRunnerUpMargin) / 2;
        var nine = (bool[,])eight.Clone();
        var (h, w) = (nine.GetLength(0), nine.GetLength(1));
        for (var i = 0; i < h * w; i++)
        {
            var probe = new TemplateSet();
            probe.Add(new GlyphTemplate("9", nine));
            probe.Best(eight, out var s);
            if (1 - s >= target) break;
            // Flip pixels in a fixed scattered order (ink and background alike).
            var k = i * 7 % (h * w);
            nine[k / w, k % w] = !nine[k / w, k % w];
        }
        digits.Add(new GlyphTemplate("9", nine));
        digits.Best(eight, out var best, out var runnerUp, out var runnerUpName);
        Assert.Equal("9", runnerUpName); // the stand-in is the runner-up of a real 8
        var lead = best - runnerUp;
        Assert.InRange(lead, TemplatePingReader.AmbiguityMargin, TemplatePingReader.FontOnlyRunnerUpMargin - 0.001);
        return (digits, icons, lead);
    }

    [Theory]
    [InlineData("11,700")]
    [InlineData("21,350")]
    public void A_tag_in_a_hud_colour_the_fixed_rule_cannot_see_is_read_by_the_learned_finder(string text)
    {
        // Anvil teal: the digits' weakest channel is 0x7e, under the fixed finder's 0xa0. The templates were harvested on the
        // Argo palette, as the real ones were; the glyph cells are shapes, so the colour does not matter to the match.
        var reader = Reader();
        var t = new SyntheticTags(palette: SyntheticTags.Anvil);
        t.AddTag(40, 30, text);

        var r = Assert.Single(reader.Read(t.Frame));
        Assert.Equal((PingReadKind.Number, (int?)int.Parse(text.Replace(",", ""))), (r.Kind, r.Number));
    }

    [Fact]
    public void The_learned_finder_stays_first_once_it_has_read_and_is_tried_only_every_few_looks_before_that()
    {
        var reader = Reader();
        var empty = new SyntheticTags(palette: SyntheticTags.Anvil).Frame;
        var t = new SyntheticTags(palette: SyntheticTags.Anvil);
        t.AddTag(40, 30, "11,700");

        Assert.False(reader.LearnedFinderInUse);
        Assert.Single(reader.Read(t.Frame));           // the first look tries it
        Assert.True(reader.LearnedFinderInUse);
        Assert.Single(reader.Read(t.Frame));           // and from then on it is used at once, on every look

        var fresh = Reader();
        Assert.Empty(fresh.Read(empty));                // first look: nothing to read, the learned finder was tried
        for (var i = 0; i < TemplatePingReader.LearnedEvery - 1; i++)
            Assert.Empty(fresh.Read(t.Frame));          // not tried again for a few looks, so a tag it alone sees waits
        Assert.Single(fresh.Read(t.Frame));             // until its turn
    }

    [Fact]
    public void A_frame_with_no_tag_reads_nothing_in_any_colour()
    {
        var reader = Reader();
        for (var i = 0; i < 12; i++)
            Assert.Empty(reader.Read(new SyntheticTags(palette: SyntheticTags.Anvil).Frame));
    }

    [Fact]
    public void A_digit_whose_runner_up_has_only_font_templates_needs_the_wider_margin()
    {
        var (digits, icons, _) = WithCloseFontNine();
        var t = new SyntheticTags();
        t.AddTag(40, 30, "18,000");

        var plain = Assert.Single(new TemplatePingReader(digits, icons).Read(t.Frame));
        var guarded = Assert.Single(new TemplatePingReader(digits, icons) { FontOnlyDigits = ['4', '9'] }.Read(t.Frame));

        // Without the rule the 8 wins on the normal margin; with 9 font-only, it is refused, never a number.
        Assert.Equal((PingReadKind.Number, (int?)18000), (plain.Kind, plain.Number));
        Assert.Equal(PingReadKind.Unclear, guarded.Kind);
        Assert.Null(guarded.Number);
        Assert.StartsWith("1?,", guarded.Raw, StringComparison.Ordinal);
    }

    [Fact]
    public void A_harvested_runner_up_keeps_the_normal_margin()
    {
        var (digits, icons, _) = WithCloseFontNine();
        var t = new SyntheticTags();
        t.AddTag(40, 30, "18,000");

        // Only 4 is font-only here: the 8's runner-up (the 9) counts as harvested, so the normal margin applies.
        var r = Assert.Single(new TemplatePingReader(digits, icons) { FontOnlyDigits = ['4'] }.Read(t.Frame));

        Assert.Equal((PingReadKind.Number, (int?)18000), (r.Kind, r.Number));
    }

    [Fact]
    public void The_runner_up_name_is_the_best_other_character()
    {
        var (digits, _) = Train();
        var eight = digits.Templates.First(t => t.Name == "8").Pixels;

        var best = digits.Best(eight, out var score, out var runnerUp, out var runnerUpName);
        digits.Best(eight, out var score2, out var runnerUp2);

        Assert.Equal("8", best!.Name);
        Assert.Equal((score, runnerUp), (score2, runnerUp2));
        var other = new TemplateSet();
        foreach (var t in digits.Templates.Where(t => t.Name != "8")) other.Add(t);
        Assert.Equal(other.Best(eight, out var otherScore)!.Name, runnerUpName);
        Assert.Equal(otherScore, runnerUp);
    }

    [Fact]
    public void Trained_names_list_every_character_harvested()
    {
        var (digits, _) = Train('4');

        Assert.Equal(["," , "0", "1", "2", "3", "5", "6", "7", "8", "9"], digits.TrainedNames.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Incomplete_set_reads_a_number_with_no_valid_untrained_digit_alternative()
    {
        // 3, 4 and 9 untrained. 7,680 is an ore number, and no way of putting 3, 4 or 9 into any of its
        // digit positions (one or several at once) gives an ore signature x count or a salvage multiple.
        var t = new SyntheticTags();
        t.AddTag(40, 30, "7,680");
        var health = new ReaderHealth();

        var reader = Reader(health, '3', '4', '9');
        var r = Assert.Single(reader.Read(t.Frame));

        Assert.Equal(PingReadKind.Number, r.Kind);
        Assert.Equal(7680, r.Number);
        Assert.Null(r.Reason);
        Assert.Equal("3,4,9", string.Join(",", reader.MissingCharacters));
        Assert.Equal("digit set incomplete: missing 3,4,9; interim reads are uniqueness-checked", health.Snapshot().Warning);
    }

    [Theory]
    [InlineData("11,700")] // 31,700 is a valid signature (one substitution)
    [InlineData("2,000")]  // 4,000 is a salvage multiple
    [InlineData("17,080")] // 13,480 is a valid signature two substitutions away (3 and 4 both misread)
    public void Incomplete_set_keeps_a_read_unclear_when_an_untrained_digit_alternative_is_valid(string text)
    {
        var t = new SyntheticTags();
        t.AddTag(40, 30, text);

        var r = Assert.Single(Reader(null, '3', '4', '9').Read(t.Frame));

        Assert.Equal(PingReadKind.Unclear, r.Kind);
        Assert.Null(r.Number);
        Assert.Equal(text, r.Raw);
        Assert.Equal(TemplatePingReader.PossibleUntrainedDigit, r.Reason);
    }

    [Fact]
    public void Reduced_untrained_set_accepts_what_only_the_missing_3_made_ambiguous()
    {
        // With 3 trained (only 4 and 9 untrained) 17,080 has no valid alternative any more; 11,700 still
        // has one (14,400), so it stays Unclear.
        var t = new SyntheticTags(width: 500);
        t.AddTag(20, 30, "17,080");
        t.AddTag(260, 30, "11,700");

        var reads = Reader(null, '4', '9').Read(t.Frame).OrderBy(r => r.Bounds.X).ToList();

        Assert.Equal(2, reads.Count);
        Assert.Equal((PingReadKind.Number, (int?)17080), (reads[0].Kind, reads[0].Number));
        Assert.Equal((PingReadKind.Unclear, TemplatePingReader.PossibleUntrainedDigit), (reads[1].Kind, reads[1].Reason));
    }

    [Theory]
    [InlineData(17080, "349", true)]
    [InlineData(17080, "49", false)]
    [InlineData(7680, "349", false)]
    [InlineData(2000, "49", true)]
    [InlineData(2_100_000_000, "349", true)] // longer than any ore number: refused, never overflows
    [InlineData(17080, "", false)]
    public void Alternative_check_covers_every_subset_of_positions(int number, string untrained, bool expected)
    {
        Assert.Equal(expected, TemplatePingReader.HasValidUntrainedAlternative(number, untrained.ToCharArray(), Mining.Core.Ores.OreCatalog.Default));
    }

    [Fact]
    public void Complete_set_reads_numbers_without_the_uniqueness_check()
    {
        var t = new SyntheticTags();
        t.AddTag(40, 30, "11,700");
        var health = new ReaderHealth();

        var reader = Reader(health);
        var r = Assert.Single(reader.Read(t.Frame));

        Assert.Equal(PingReadKind.Number, r.Kind);
        Assert.Equal(11700, r.Number);
        Assert.Empty(reader.MissingCharacters);
        Assert.Null(health.Snapshot().Warning);
    }

    [Fact]
    public void Missing_comma_template_never_gives_a_number()
    {
        var t = new SyntheticTags();
        t.AddTag(40, 30, "17,080");

        var r = Assert.Single(Reader(null, ',').Read(t.Frame));

        Assert.Equal(PingReadKind.Unclear, r.Kind);
        Assert.Null(r.Number);
    }

    [Fact]
    public void Held_out_digit_is_never_read_as_a_number()
    {
        var t = new SyntheticTags();
        t.AddTag(40, 30, "1,450");

        var r = Assert.Single(Reader(null, '4').Read(t.Frame));

        Assert.Equal(PingReadKind.Unclear, r.Kind);
        Assert.Null(r.Number);
    }

    [Theory]
    [InlineData("0,150")]
    [InlineData("1150")]
    [InlineData("01")]
    public void Leading_zero_or_missing_grouping_is_unclear(string text)
    {
        var t = new SyntheticTags();
        t.AddTag(40, 30, text);

        var r = Assert.Single(Reader().Read(t.Frame));

        Assert.Equal(PingReadKind.Unclear, r.Kind);
        Assert.Equal(text, r.Raw);
    }

    [Fact]
    public void Ladder_steps_need_a_wider_ambiguity_margin()
    {
        Assert.Equal(TemplatePingReader.AmbiguityMargin, TemplatePingReader.MarginFor(1.0));
        Assert.Equal(0.06, TemplatePingReader.MarginFor(0.9));
        Assert.Equal(0.06, TemplatePingReader.MarginFor(1.1));
    }

    [Fact]
    public void Rock_tag_reads_its_number()
    {
        var t = new SyntheticTags();
        var box = t.AddTag(40, 30, "2,150");

        var reads = Reader().Read(t.Frame);

        var r = Assert.Single(reads);
        Assert.Equal(PingReadKind.Number, r.Kind);
        Assert.Equal(2150, r.Number);
        Assert.Equal("2,150", r.Raw);
        Assert.True(r.Confidence >= TemplatePingReader.ConfidenceFloor);
        Assert.InRange(r.Bounds.X, box.X, box.X + 10);
        Assert.InRange(r.Bounds.X + r.Bounds.Width, box.X + box.Width - 10, box.X + box.Width);
    }

    [Fact]
    public void Unknown_icon_is_unclear_and_never_a_number()
    {
        var t = new SyntheticTags();
        t.AddTag(40, 30, "2,150", rockIcon: false);

        var r = Assert.Single(Reader().Read(t.Frame));

        Assert.Equal(PingReadKind.Unclear, r.Kind);
        Assert.Null(r.Number);
        Assert.Equal("2,150", r.Raw);
        Assert.True(r.UnknownIcon);
    }

    [Fact]
    public void Unknown_icon_with_unreadable_digits_is_still_reported_for_capture()
    {
        // Backup B (Task 15) saves unknown-icon tags, so they are not dropped even when a digit is unreadable.
        var t = new SyntheticTags();
        t.AddTag(40, 30, "1,450", rockIcon: false);

        var r = Assert.Single(Reader(null, '4').Read(t.Frame));

        Assert.Equal(PingReadKind.Unclear, r.Kind);
        Assert.True(r.UnknownIcon);
        Assert.Null(r.Number);
    }

    [Fact]
    public void Unknown_icon_beside_text_with_no_digit_read_at_all_is_not_a_tag()
    {
        // Chat lines, menus and rock labels (seen on a tester's 3440x1440 frames): letters can fall into a "1,234" shape
        // beside something icon-like, but not one of them reads as a digit. Such a find was shown as "Reading..." over the chat.
        var t = new SyntheticTags(width: 700);
        t.AddTag(40, 30, "4,444", rockIcon: false);   // no digit read
        t.AddTag(400, 30, "4,441", rockIcon: false);  // one digit of four: as chat read "?????11" (letters l and i as 1)

        Assert.Empty(Reader(null, '4').Read(t.Frame));
    }

    [Fact]
    public void Unknown_icon_with_fewer_than_four_digits_or_no_grouping_is_not_a_tag()
    {
        // Icon-like shapes beside a few light glyphs are everywhere in the HUD.
        var t = new SyntheticTags(width: 500);
        t.AddTag(20, 30, "215", rockIcon: false);
        t.AddTag(200, 30, "21500", rockIcon: false);

        Assert.Empty(Reader().Read(t.Frame));
    }

    [Fact]
    public void Held_out_digit_keeps_the_other_characters_in_raw()
    {
        var t = new SyntheticTags();
        t.AddTag(40, 30, "1,450");

        var r = Assert.Single(Reader(null, '4').Read(t.Frame));

        Assert.Equal(PingReadKind.Unclear, r.Kind);
        Assert.Null(r.Number);
        Assert.False(r.UnknownIcon);
        Assert.Matches(@"^1,.50$", r.Raw!);
    }

    [Fact]
    public void Chain_of_unknown_icons_only_is_a_ship()
    {
        var t = new SyntheticTags(width: 700);
        var a = t.AddTag(30, 30, "20,000", rockIcon: false);
        var b = t.AddTag(a.X + a.Width + 8, 30, "1,450", rockIcon: false);
        t.AddTag(b.X + b.Width + 8, 30, "20,100", rockIcon: false);

        var r = Assert.Single(Reader(null, '4').Read(t.Frame));

        Assert.Equal(PingReadKind.Ship, r.Kind);
        Assert.True(r.UnknownIcon);
    }

    [Theory]
    [InlineData(8, true)]   // the normal gap (0.58 H by the finder's measure; the game's is about 0.55 H)
    [InlineData(10, true)]  // 0.75 H: still a tag
    [InlineData(12, false)] // 0.92 H: what a lost narrow leading "1" leaves (13,200 read as 3,200)
    public void A_tag_whose_text_starts_too_far_from_its_icon_is_not_a_tag(int iconGap, bool found)
    {
        var t = new SyntheticTags();
        t.AddTag(40, 30, "3,200", iconGap: iconGap);

        Assert.Equal(found, PingTagFinder.FindTags(PingTagFinder.Analyse(t.Frame)).Count == 1);
    }

    [Fact]
    public void A_lost_leading_digit_does_not_read_as_a_number()
    {
        // 13,200 whose narrow "1" was lost: "3,200" (Savrilium x1) starting a "1" further from the icon.
        var t = new SyntheticTags();
        t.AddTag(40, 30, "3,200", iconGap: 12);

        Assert.DoesNotContain(Reader().Read(t.Frame), r => r.Kind == PingReadKind.Number);
    }

    [Fact]
    public void Light_digits_without_a_tag_icon_are_not_a_tag()
    {
        var t = new SyntheticTags();
        t.AddBareText(60, 40, "1,250");

        Assert.Empty(Reader().Read(t.Frame));
    }

    [Fact]
    public void Synthetic_ShipPairIsShip()
    {
        // Backup A: two numeric tags on one line, a gap under two tag heights, whatever their icons.
        var t = new SyntheticTags(width: 500);
        var a = t.AddTag(40, 30, "20,000");
        var b = t.AddTag(a.X + a.Width + 8, 30, "20,100");

        var reads = Reader().Read(t.Frame);

        var r = Assert.Single(reads);
        Assert.Equal(PingReadKind.Ship, r.Kind);
        Assert.Null(r.Number);
        Assert.InRange(r.Bounds.X, a.X, a.X + 10);
        Assert.InRange(r.Bounds.X + r.Bounds.Width, b.X + b.Width - 10, b.X + b.Width);
    }

    [Fact]
    public void Synthetic_three_adjacent_tags_are_one_ship()
    {
        // A contact can show three signatures at once (e.g. emissive, IR and EM): still one ship.
        var t = new SyntheticTags(width: 700);
        var a = t.AddTag(30, 30, "20,000");
        var b = t.AddTag(a.X + a.Width + 8, 30, "1,200", rockIcon: false);
        var c = t.AddTag(b.X + b.Width + 8, 30, "20,100", rockIcon: false);

        var r = Assert.Single(Reader().Read(t.Frame));

        Assert.Equal(PingReadKind.Ship, r.Kind);
        Assert.Null(r.Number);
        Assert.InRange(r.Bounds.X, a.X, a.X + 10);
        Assert.InRange(r.Bounds.X + r.Bounds.Width, c.X + c.Width - 10, c.X + c.Width);
    }

    /// <summary>
    /// A rock tag, then (on the same line, within a ship-pair gap) a tag with an unknown icon whose digits are
    /// welded to another contact's label drawn just under them (Task 3 weld recovery; on 044156 the label
    /// also hides the pin's base). Returns the rock tag's box.
    /// </summary>
    private static (SyntheticTags Frame, PixelRect Rock, PixelRect Welded) RockBesideWeldedUnknownTag(bool rockFirst = true)
    {
        var t = new SyntheticTags(width: 500, palette: SyntheticTags.Indigo);
        PixelRect rock, welded;
        if (rockFirst)
        {
            rock = t.AddTag(20, 30, "2,150");
            welded = t.AddTag(rock.X + rock.Width + 8, 30, "14,000", rockIcon: false, font: SyntheticTags.BoldGlyphs);
        }
        else
        {
            welded = t.AddTag(20, 30, "14,000", rockIcon: false, font: SyntheticTags.BoldGlyphs);
            rock = t.AddTag(welded.X + welded.Width + 8, 30, "2,150");
        }
        // The label's top row touches the welded tag's digit bottom row (text starts at x + 22 + 8, y + 7).
        t.AddBareText(welded.X + 30, 30 + 7 + 12, "1000", SyntheticTags.BoldGlyphs);
        return (t, rock, welded);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Welded_unknown_icon_tag_never_turns_a_rock_tag_beside_it_into_a_ship(bool rockFirst)
    {
        // A welded line passes as a tag on its text shape alone (IsTagShaped) even with an unknown icon. Its icon may
        // be hidden by the very label it is welded to, so it is no evidence of a ship: it must not chain with the
        // rock tag. Neither tag gives a number either: the rock is refused while such a tag sits beside it.
        var (t, rock, welded) = RockBesideWeldedUnknownTag(rockFirst);
        var tags = PingTagFinder.FindTags(PingTagFinder.Analyse(t.Frame));
        Assert.Contains(tags, c => c.Welded && c.Bounds.X >= welded.X && c.Bounds.X < welded.X + welded.Width);

        var reads = Reader().Read(t.Frame);

        Assert.DoesNotContain(reads, r => r.Kind == PingReadKind.Ship);
        Assert.DoesNotContain(reads, r => r.Kind == PingReadKind.Number);
        var r1 = Assert.Single(reads, r => r.Bounds.X >= rock.X && r.Bounds.X < rock.X + rock.Width);
        Assert.Equal((PingReadKind.Unclear, false, TemplatePingReader.BesideHiddenIconTag), (r1.Kind, r1.UnknownIcon, r1.Reason));
        var r2 = Assert.Single(reads, r => r.Bounds.X >= welded.X && r.Bounds.X < welded.X + welded.Width);
        Assert.Equal((PingReadKind.Unclear, true), (r2.Kind, r2.UnknownIcon));
    }

    [Fact]
    public void Refusal_beside_a_hidden_icon_tag_holds_on_every_ladder_step()
    {
        // Task 4a carried finding: the welded tag is found at 1.0, so the rock is refused there; if weld recovery
        // fails at another ladder step the welded tag vanishes and the rock alone would read as a confident
        // Number. Simulated by dropping the welded candidate at every step but 1.0. The frame must stay refused.
        var (t, rock, _) = RockBesideWeldedUnknownTag();
        var reader = Reader();
        reader.CandidateSource = (analysis, factor) =>
        {
            var all = TemplatePingReader.Candidates(analysis, 1.0);
            return factor == 1.0 ? all : all.Where(c => !c.Welded).ToList();
        };

        // Several frames in a row: the ladder remembers the step that read last and tries it first next time, so the
        // refusal must hold on every frame (two agreeing Numbers would pass the two-reads rule).
        for (var frame = 0; frame < 4; frame++)
        {
            var reads = reader.Read(t.Frame);

            Assert.DoesNotContain(reads, r => r.Kind == PingReadKind.Number);
            var r1 = Assert.Single(reads, r => r.Bounds.X >= rock.X && r.Bounds.X < rock.X + rock.Width);
            Assert.Equal((PingReadKind.Unclear, TemplatePingReader.BesideHiddenIconTag), (r1.Kind, r1.Reason));
        }
        Assert.Equal(1.0, reader.Scales.Factor); // a refused frame never teaches the ladder its factor
    }

    [Fact]
    public void Refusal_holds_when_the_ladder_starts_at_a_step_that_misses_the_welded_tag()
    {
        // The remembered factor (x0.9, from an earlier frame) is tried first and reads the rock confidently; only
        // 1.0, never reached on the old code, sees the welded tag. The frame must still be refused.
        var (t, _, _) = RockBesideWeldedUnknownTag();
        var reader = Reader();
        reader.Scales.Observe(t.Frame.Height);
        reader.Scales.Remember(0.9);
        reader.CandidateSource = (analysis, factor) =>
        {
            var all = TemplatePingReader.Candidates(analysis, 1.0);
            return factor == 1.0 ? all : all.Where(c => !c.Welded).ToList();
        };

        for (var frame = 0; frame < 3; frame++)
            Assert.DoesNotContain(reader.Read(t.Frame), r => r.Kind == PingReadKind.Number);
    }

    [Fact]
    public void A_tag_reading_carries_its_text_bounds()
    {
        var t = new SyntheticTags();
        var box = t.AddTag(40, 30, "2,150");

        var r = Assert.Single(Reader().Read(t.Frame));

        // The text starts at x + 22 + 8 and y + 7 (SyntheticTags.AddTag), clear of the icon.
        var text = Assert.NotNull(r.TextBounds);
        Assert.InRange(text.X, box.X + 22 + 8 - 1, box.X + 22 + 8 + 1);
        Assert.InRange(text.Y, box.Y + 6, box.Y + 8);
        Assert.True(text.X + text.Width <= box.X + box.Width && text.Y + text.Height <= box.Y + box.Height);
    }

    [Fact]
    public void Rock_tag_beside_an_unwelded_unknown_icon_tag_is_still_a_ship()
    {
        // Backup A is unchanged for ordinary tags: adjacent tags are one ship whatever their icons.
        var t = new SyntheticTags(width: 500, palette: SyntheticTags.Indigo);
        var rock = t.AddTag(20, 30, "2,150");
        t.AddTag(rock.X + rock.Width + 8, 30, "14,000", rockIcon: false, font: SyntheticTags.BoldGlyphs);

        Assert.Equal(PingReadKind.Ship, Assert.Single(Reader().Read(t.Frame)).Kind);
    }

    [Fact]
    public void Synthetic_indigo_hud_tag_reads_like_an_orange_one()
    {
        // Templates are harvested from orange-HUD tags; the finder must not assume a HUD colour.
        var t = new SyntheticTags(palette: SyntheticTags.Indigo);
        t.AddTag(40, 30, "2,150");

        var r = Assert.Single(Reader().Read(t.Frame));

        Assert.Equal(PingReadKind.Number, r.Kind);
        Assert.Equal(2150, r.Number);
    }

    [Fact]
    public void Synthetic_SeveralContacts_one_reading_per_tag()
    {
        var t = new SyntheticTags(width: 600, height: 160);
        t.AddTag(20, 20, "1,250");
        t.AddTag(300, 20, "2,000"); // same line, far apart: two rocks, not a ship
        t.AddTag(150, 110, "15,500");

        var numbers = Reader().Read(t.Frame).Select(r => (r.Kind, r.Number)).OrderBy(r => r.Number).ToList();

        Assert.Equal([(PingReadKind.Number, 1250), (PingReadKind.Number, 2000), (PingReadKind.Number, (int?)15500)], numbers);
    }

    [Fact]
    public void Hud_scale_ladder_finds_tags_drawn_larger_and_reports_it()
    {
        // Drawn 1.4x: digits 17 px high, outside the reference range; x0.9 brings them back.
        var t = new SyntheticTags(scale: 1.4);
        t.AddTag(40, 30, "2,150");
        var health = new ReaderHealth();
        var reader = Reader(health);

        var r = Assert.Single(reader.Read(t.Frame));

        Assert.Equal(PingReadKind.Number, r.Kind);
        Assert.Equal(2150, r.Number);
        Assert.Equal(0.9, reader.Scales.Factor);
        Assert.Equal(1, health.Snapshot().ScaleLadderHits);
        Assert.Equal(0.9, health.Snapshot().ScaleFactor);

        // Remembered: the next frame starts at x0.9, so no second ladder hit.
        Assert.Equal(2150, Assert.Single(reader.Read(t.Frame)).Number);
        Assert.Equal(1, health.Snapshot().ScaleLadderHits);
    }

    /// <summary>
    /// The Argo HUD on the user's FOV-85 frames draws tag digits 17-19 px high at 4K (1.5x the reference 12): no step of
    /// 1.0, x0.9 or x1.1 holds them (up to 17.8 px), so clear tags were never read. The x0.7 step (12.9-22.9 px) does.
    /// </summary>
    [Fact]
    public void Hud_scale_ladder_reads_tags_drawn_one_and_a_half_times_larger()
    {
        var t = new SyntheticTags(scale: 1.5);
        t.AddTag(40, 30, "2,150");
        var health = new ReaderHealth();
        var reader = Reader(health);

        var r = Assert.Single(reader.Read(t.Frame));

        Assert.Equal(PingReadKind.Number, r.Kind);
        Assert.Equal(2150, r.Number);
        Assert.Equal(0.7, reader.Scales.Factor);
        Assert.Equal(0.7, health.Snapshot().ScaleFactor);
    }

    /// <summary>
    /// argo-fov85-0007: "14,400" with digits 17 and 18 px high. x0.9 used to make "14,4" of it (a confident Unclear that
    /// the ladder then remembered); now the line is cut short there and x0.7 reads the whole tag.
    /// </summary>
    [Fact]
    public void A_tag_with_digits_a_pixel_apart_in_height_is_read_whole_or_not_at_all()
    {
        var reader = Reader();

        var reads = reader.Read(PingTagFinderTests.UnevenLargeTag());

        Assert.DoesNotContain(reads, r => r.Raw is "14,4" or "14,");
        var r = Assert.Single(reads);
        Assert.Equal(PingReadKind.Number, r.Kind);
        Assert.Equal(14400, r.Number);
        Assert.Equal(0.7, reader.Scales.Factor);
    }

    /// <summary>The harvester cuts tags drawn larger too (the user's own FOV-85 tags), with the ladder's height ranges.</summary>
    [Fact]
    public void Harvest_cuts_a_tag_drawn_one_and_a_half_times_larger()
    {
        var t = new SyntheticTags(scale: 1.5);
        t.AddTag(40, 30, "2,150");
        var region = new PixelRect(100, 50, 80, 40); // the text (x 105-161, y 56-79 with the comma), in the 1.5x frame's pixels

        var glyphs = TemplateHarvester.HarvestText(t.Frame, region, "2,150");

        Assert.Equal(["2", ",", "1", "5", "0"], glyphs.Select(g => g.Name));
        Assert.All(glyphs, g => Assert.Equal(27, g.Pixels.GetLength(0))); // cells 1.5 digit heights (18 px) deep
    }

    /// <summary>
    /// argo-fov85-0008 (15,600): only the "1" is 17 px high, so x0.9 already finds a short line ("1" and the comma) in
    /// the region. The harvester takes the first step whose line has as many glyphs as the text.
    /// </summary>
    [Fact]
    public void Harvest_skips_a_step_that_finds_only_part_of_the_text()
    {
        var t = new SyntheticTags(scale: 1.5);
        t.AddTag(40, 30, "15,600");
        var f = t.Frame;
        var (r, g, b) = SyntheticTags.Orange.Box;
        for (var x = 105; x < 116; x++) // the "1" (unscaled x 70-76): its top row in the box colour, 17 px high
        {
            var o = (56 * f.Width + x) * 4;
            (f.Bgra[o], f.Bgra[o + 1], f.Bgra[o + 2]) = (b, g, r);
        }

        var glyphs = TemplateHarvester.HarvestText(f, new PixelRect(100, 50, 90, 40), "15,600");

        Assert.Equal(["1", "5", ",", "6", "0", "0"], glyphs.Select(x => x.Name));
    }

    [Fact]
    public void Reference_scale_tags_need_no_ladder()
    {
        var t = new SyntheticTags();
        t.AddTag(40, 30, "2,150");
        var health = new ReaderHealth();
        var reader = Reader(health);

        Assert.Equal(2150, Assert.Single(reader.Read(t.Frame)).Number);
        Assert.Equal(1.0, reader.Scales.Factor);
        Assert.Equal(0, health.Snapshot().ScaleLadderHits);
    }

    [Fact]
    public void Scale_tracker_forgets_its_factor_when_the_frame_height_changes()
    {
        var s = new ScaleTracker();
        s.Observe(2160);
        s.Remember(1.1);
        s.Observe(2160);
        Assert.Equal(1.1, s.Factor);

        s.Observe(1440);
        Assert.Equal(1.0, s.Factor);
        Assert.Equal([1.0, 0.9, 1.1, 0.7], s.Ladder());
        s.Remember(0.9);
        Assert.Equal([0.9, 1.0, 1.1, 0.7], s.Ladder());
        s.Remember(0.7);
        Assert.Equal([0.7, 1.0, 0.9, 1.1], s.Ladder());
    }

    [Fact]
    public void Template_set_round_trips_through_a_folder()
    {
        var (digits, _) = Train();
        var folder = Path.Combine(Path.GetTempPath(), "mining-templates-" + Guid.NewGuid().ToString("N"));
        try
        {
            digits.Save(folder);
            var loaded = TemplateSet.Load(folder);

            Assert.Equal(digits.Templates.Select(g => g.Name).Order(), loaded.Templates.Select(g => g.Name).Order());
            foreach (var g in digits.Templates)
            {
                var best = loaded.Best(g.Pixels, out var score);
                Assert.Equal(g.Name, best?.Name);
                Assert.True(score > 0.999);
            }
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Best_reports_the_runner_up_among_other_characters()
    {
        var (digits, _) = Train();
        var one = digits.Templates.First(t => t.Name == "1");

        var best = digits.Best(one.Pixels, out var score, out var runnerUp);

        Assert.Equal("1", best?.Name);
        Assert.True(score > 0.999);
        Assert.InRange(runnerUp, -1, score - TemplatePingReader.AmbiguityMargin);
    }

    [Fact]
    public void Empty_template_set_has_no_best()
    {
        Assert.Null(new TemplateSet().Best(new bool[4, 4], out var score));
        Assert.Equal(0, score);
        Assert.Empty(TemplateSet.Load(Path.Combine(Path.GetTempPath(), "no-such-folder-" + Guid.NewGuid().ToString("N"))).Templates);
    }

    [Fact]
    public void Harvest_refuses_when_the_glyph_count_differs_from_the_text()
    {
        var t = new SyntheticTags();
        var box = t.AddTag(10, 10, "1,250");

        Assert.Throws<InvalidOperationException>(() => TemplateHarvester.HarvestText(t.Frame, box, "1250"));
    }

    // ---- Targeted-ship strip (small violet icons). A ship group's numbers are ignored: no ship number is asserted. ----

    private static bool Contains(PixelRect outer, PixelRect inner) =>
        inner.X >= outer.X && inner.Y >= outer.Y
        && inner.X + inner.Width <= outer.X + outer.Width
        && inner.Y + inner.Height <= outer.Y + outer.Height;

    [Fact]
    public void Synthetic_ship_strip_of_three_boxes_is_one_ship_covering_all()
    {
        var t = new SyntheticTags(width: 700);
        var a = t.AddStripTag(30, 30, "24,000");
        var b = t.AddStripTag(a.X + a.Width + 6 + 8, 30, "24,000");
        var c = t.AddStripTag(b.X + b.Width + 6 + 8, 30, "4,048");

        // The finder sees each box as a strip tag (and FindTags, the rock-pin finder, sees none).
        var analysis = PingTagFinder.Analyse(t.Frame);
        Assert.Equal(3, PingTagFinder.FindShipStripTags(analysis).Count);
        Assert.Empty(PingTagFinder.FindTags(analysis));

        // Incomplete digit set as today: the gate never stops a ship group.
        var reads = Reader(null, '3', '4', '9').Read(t.Frame);

        var ship = Assert.Single(reads);
        Assert.Equal(PingReadKind.Ship, ship.Kind);
        Assert.DoesNotContain(reads, r => r.Kind == PingReadKind.Number);
        foreach (var box in new[] { a, b, c })
            Assert.True(Contains(ship.Bounds, box), $"Ship bounds {ship.Bounds} do not contain {box}");
        // A strip box's icon is never classified (it is a ship's signature), so it is not an unknown ping icon: flagged, every
        // ship on screen went into the unclear-read log and the unknown-tag captures.
        Assert.False(ship.UnknownIcon);
    }

    [Fact]
    public void Synthetic_lone_strip_box_reads_nothing()
    {
        var t = new SyntheticTags();
        t.AddStripTag(60, 40, "24,000");

        Assert.Single(PingTagFinder.FindShipStripTags(PingTagFinder.Analyse(t.Frame)));
        Assert.Empty(Reader().Read(t.Frame));
    }

    [Fact]
    public void Synthetic_rock_tag_beside_a_strip_box_stays_a_rock_reading()
    {
        // A strip box never chains with a rock-pin tag: the rock keeps its own reading.
        var t = new SyntheticTags(width: 500);
        var rock = t.AddTag(30, 30, "2,150");
        t.AddStripTag(rock.X + rock.Width + 8, 33, "24,000");

        var reads = Reader().Read(t.Frame);

        var r = Assert.Single(reads);
        Assert.Contains(r.Kind, new[] { PingReadKind.Number, PingReadKind.Unclear });
        Assert.DoesNotContain(reads, x => x.Kind == PingReadKind.Ship);
        Assert.InRange(r.Bounds.X, rock.X, rock.X + rock.Width);
        Assert.True(r.Bounds.X + r.Bounds.Width <= rock.X + rock.Width, $"rock reading {r.Bounds} spills past its box {rock}");
    }

    [Theory]
    // Measured strip icons, dark and bright scenes.
    [InlineData(147, 108, 243, true)]
    [InlineData(193, 175, 254, true)]
    [InlineData(150, 125, 251, true)]
    // Thresholds: blue at least 150, blue - green at least 45, blue - red at least 35.
    [InlineData(115, 105, 150, true)]
    [InlineData(115, 105, 149, false)]
    [InlineData(115, 106, 150, false)]
    [InlineData(116, 105, 150, false)]
    // White and cyan text, orange HUD, the dark-violet strip box (too dark), a grey-blue icon.
    [InlineData(255, 255, 255, false)]
    [InlineData(0xbc, 0xff, 0xff, false)]
    [InlineData(0xff, 0xad, 0x7d, false)]
    [InlineData(0x28, 0x23, 0x69, false)]
    [InlineData(180, 200, 214, false)]
    public void IsViolet_thresholds(byte r, byte g, byte b, bool violet)
    {
        Assert.Equal(violet, PingTagFinder.IsViolet(r, g, b));
    }
}

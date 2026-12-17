namespace JoinFS.Tests;

/// <summary>
/// The aircraft type in SimConnect's ATC MODEL string (AtcModelText): the localisation key's prefix and its
/// .&lt;index&gt;.&lt;variant&gt; ending go, the type stays.
/// </summary>
public class AtcModelTextTests
{
    [Theory]
    [InlineData("TT:ATCCOM.AC_MODEL_B738.0.text", "B738")]
    [InlineData("TT:ATCCOM.AC_MODEL_BE35.0.tts", "BE35")]
    [InlineData("TT:ATCCOM.AC_MODEL DA40.0.text", "DA40")]
    [InlineData("TTATCCOM.AC_MODEL_C172.0.text", "C172")]
    [InlineData("TTATCCOM.AC_MODEL SR22.0.tts", "SR22")]
    [InlineData("ATCCOM.AC_MODEL_TBM9.0.tts", "TBM9")]
    [InlineData("ATCCOM.AC_MODEL A20N.0.text", "A20N")]
    [InlineData("$$:C700", "C700")]
    public void The_localisation_key_around_the_type_goes(string atcModel, string expected)
    {
        Assert.Equal(expected, AtcModelText.Clean(atcModel));
    }

    [Theory]
    // what the MSFS 2024 V35B Bonanza left in the field test of 2026-12-16
    [InlineData("BE35.0.tts", "BE35")]
    [InlineData("BE35.0.text", "BE35")]
    [InlineData("BE35.12.text", "BE35")]
    public void Any_index_and_variant_ending_goes(string atcModel, string expected)
    {
        Assert.Equal(expected, AtcModelText.Clean(atcModel));
    }

    [Theory]
    // ATC MODEL is a 32-character field: a long name cuts the variant short (docs/recording/jfs2/README.md, limit 9)
    [InlineData("ATCCOM.AC_MODEL TIGER MOTH.0.tex", "TIGER MOTH")]
    [InlineData("TT:ATCCOM.AC_MODEL_TIGER MOTH.0.", "TIGER MOTH")]
    public void An_ending_cut_short_by_the_field_length_goes_too(string atcModel, string expected)
    {
        Assert.Equal(expected, AtcModelText.Clean(atcModel));
    }

    [Theory]
    [InlineData("B738", "B738")]
    [InlineData("Boeing 737-800", "Boeing 737-800")]
    [InlineData("A320.0", "A320.0")]
    [InlineData(" C172 ", "C172")]
    [InlineData("", "")]
    public void A_type_without_a_key_is_kept(string atcModel, string expected)
    {
        Assert.Equal(expected, AtcModelText.Clean(atcModel));
    }

    [Fact]
    public void Nothing_reported_is_no_type()
    {
        Assert.Equal("", AtcModelText.Clean(null));
    }
}

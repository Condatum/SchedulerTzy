using SchedulerTzy.Web.Services;

namespace SchedulerTzy.Tests;

public class YouTubeUrlParserTests
{
    [Theory]
    [InlineData("https://www.youtube.com/playlist?list=PLrAXtmErZgOeiKm4sgNOknGvNjby9efdf", "PLrAXtmErZgOeiKm4sgNOknGvNjby9efdf")]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ&list=PLrAXtmErZgOeiKm4sgNOknGvNjby9efdf", "PLrAXtmErZgOeiKm4sgNOknGvNjby9efdf")]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ&list=UU_x5XG1OV2P6uZZ5FSM9Ttw", "UU_x5XG1OV2P6uZZ5FSM9Ttw")]
    [InlineData("https://music.youtube.com/playlist?list=OLAK5uy_k123456789012345678901234567890", "OLAK5uy_k123456789012345678901234567890")]
    [InlineData("https://www.youtube.com/playlist?list=FL1234567890123456789012", "FL1234567890123456789012")]
    [InlineData("https://youtu.be/dQw4w9WgXcQ?list=PLrAXtmErZgOeiKm4sgNOknGvNjby9efdf", "PLrAXtmErZgOeiKm4sgNOknGvNjby9efdf")]
    [InlineData("https://www.youtube.com/embed/videoseries?list=PLrAXtmErZgOeiKm4sgNOknGvNjby9efdf", "PLrAXtmErZgOeiKm4sgNOknGvNjby9efdf")]
    [InlineData("www.youtube.com/playlist?list=PLrAXtmErZgOeiKm4sgNOknGvNjby9efdf", "PLrAXtmErZgOeiKm4sgNOknGvNjby9efdf")]
    [InlineData("PLrAXtmErZgOeiKm4sgNOknGvNjby9efdf", "PLrAXtmErZgOeiKm4sgNOknGvNjby9efdf")]
    [InlineData("  PL12345678901  ", "PL12345678901")]
    public void Parse_ValidPlaylistInputs_ReturnsPlaylist(string input, string expectedId)
    {
        var result = YouTubeUrlParser.Parse(input);

        Assert.True(result.IsValid);
        Assert.Equal(YouTubeInputKind.Playlist, result.Kind);
        Assert.Equal(expectedId, result.Id);
    }

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ&list=RDdQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ&list=RDMMdQw4w9WgXcQ&index=2", "dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ&list=WL", "dQw4w9WgXcQ")]
    public void Parse_MixOrNonImportableListWithVideo_FallsBackToVideo(string input, string expectedVideoId)
    {
        var result = YouTubeUrlParser.Parse(input);

        Assert.True(result.IsValid);
        Assert.Equal(YouTubeInputKind.Video, result.Kind);
        Assert.Equal(expectedVideoId, result.Id);
    }

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ&t=42s", "dQw4w9WgXcQ")]
    [InlineData("https://m.youtube.com/watch?v=dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("youtube.com/watch?v=dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("https://youtu.be/dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("https://youtu.be/dQw4w9WgXcQ?si=abc123&t=10", "dQw4w9WgXcQ")]
    [InlineData("youtu.be/dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/shorts/dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/shorts/dQw4w9WgXcQ/", "dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/embed/dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ?autoplay=1", "dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/live/dQw4w9WgXcQ?feature=share", "dQw4w9WgXcQ")]
    [InlineData("dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("  aB3_dE-9xY0  ", "aB3_dE-9xY0")]
    [InlineData("PL123456789", "PL123456789")]
    public void Parse_ValidVideoInputs_ReturnsVideo(string input, string expectedId)
    {
        var result = YouTubeUrlParser.Parse(input);

        Assert.True(result.IsValid);
        Assert.Equal(YouTubeInputKind.Video, result.Kind);
        Assert.Equal(expectedId, result.Id);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("invalid")]
    [InlineData("not a youtube url")]
    [InlineData("PL123")]
    [InlineData("PL1234567890")]
    [InlineData("too_short")]
    [InlineData("too_long_video_id_123")]
    [InlineData("https://example.com/watch?v=dQw4w9WgXcQ")]
    [InlineData("https://notyoutube.com/playlist?list=PLrAXtmErZgOeiKm4sgNOknGvNjby9efdf")]
    [InlineData("https://www.youtube.com/playlist?list=RDdQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/playlist?list=invalid")]
    [InlineData("https://www.youtube.com/playlist?list=")]
    [InlineData("https://www.youtube.com/watch?v=short")]
    [InlineData("https://www.youtube.com/channel/UC_x5XG1OV2P6uZZ5FSM9Ttw")]
    [InlineData("https://www.youtube.com/@GoogleDevelopers")]
    [InlineData("https://www.youtube.com/embed/videoseries")]
    [InlineData("ftp://youtube.com/watch?v=dQw4w9WgXcQ")]
    [InlineData("javascript:alert(1)")]
    public void Parse_InvalidInputs_ReturnsInvalid(string? input)
    {
        var result = YouTubeUrlParser.Parse(input);

        Assert.False(result.IsValid);
        Assert.Equal(YouTubeInputKind.Invalid, result.Kind);
        Assert.Equal(string.Empty, result.Id);
    }
}

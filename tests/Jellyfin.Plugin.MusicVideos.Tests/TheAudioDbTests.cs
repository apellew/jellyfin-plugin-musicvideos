using System.Linq;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.MusicVideos.Providers;
using Jellyfin.Plugin.MusicVideos.TheAudioDb;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using Xunit;

namespace Jellyfin.Plugin.MusicVideos.Tests;

// Made-up responses in TheAudioDB's shape: none of its data is kept in this repository.
public class TheAudioDbTests
{
    private const string Search = """
    {"track":[
      {"idTrack":"1","strTrack":"Song (Remix)","strArtist":"Band","strMusicBrainzArtistID":"a1","strMusicVid":"https://example.invalid/v1"},
      {"idTrack":"2","strTrack":"Song","strArtist":"Band","strMusicBrainzArtistID":"a1","strMusicVid":null,"strMusicVidScreen1":null},
      {"idTrack":"3","strTrack":"Song","strArtist":"Band","strMusicBrainzArtistID":"a1","strMusicVid":"https://example.invalid/v3",
       "strMusicVidDirector":"A Director","strDescriptionEN":"About the video.",
       "strMusicVidScreen1":"https://example.invalid/s1.jpg","strMusicVidScreen2":"https://example.invalid/s2.jpg","strMusicVidScreen3":""},
      {"idTrack":"4","strTrack":"Song","strArtist":"Other Band","strMusicBrainzArtistID":"a2","strMusicVid":"https://example.invalid/v4"}
    ]}
    """;

    [Fact]
    public void ParsesTracks()
    {
        var t = TheAudioDbClient.ParseTracks(Search);
        Assert.Equal(4, t.Count);
        Assert.Equal(new[] { "https://example.invalid/s1.jpg", "https://example.invalid/s2.jpg" }, t[2].Screens);
        Assert.False(t[1].HasVideoData);
        Assert.Empty(TheAudioDbClient.ParseTracks("{\"track\":null}"));
        Assert.Empty(TheAudioDbClient.ParseTracks("not json"));
        Assert.Empty(TheAudioDbClient.ParseTracks(null));
    }

    [Fact]
    public void PicksTheSameSongByTheSameArtistWithVideoData()
    {
        var t = TheAudioDbClient.ParseTracks(Search);
        Assert.Equal("3", TheAudioDbClient.PickTrack(t, "Band", "a1", "Song")!.Id);
        Assert.Equal("3", TheAudioDbClient.PickTrack(t, "band", null, "song")!.Id);
        Assert.Equal("4", TheAudioDbClient.PickTrack(t, "Other Band", "a2", "Song")!.Id);
        Assert.Null(TheAudioDbClient.PickTrack(t, "Nobody", "a9", "Song"));
    }

    [Fact]
    public void FillsDescriptionDirectorAndId()
    {
        var track = TheAudioDbClient.ParseTracks(Search)[2];
        var r = new MetadataResult<MusicVideo> { Item = new MusicVideo() };
        MusicVideoMetadataProvider.FillFromTheAudioDb(r, track);
        Assert.Equal("About the video.", r.Item.Overview);
        Assert.Equal("3", r.Item.GetProviderId(TheAudioDbClient.TrackIdKey));
        var director = Assert.Single(r.People);
        Assert.Equal("A Director", director.Name);
        Assert.Equal(PersonKind.Director, director.Type);
    }

    [Fact]
    public void OffersStillsAsImages()
    {
        var images = TheAudioDbImageProvider.ToImages(TheAudioDbClient.ParseTracks(Search)[2], "x").ToList();
        Assert.Single(images, i => i.Type == ImageType.Primary);
        Assert.Equal(2, images.Count(i => i.Type == ImageType.Backdrop));
        Assert.Equal(2, images.Count(i => i.Type == ImageType.Thumb));
    }
}

using Orake.Client.Graphics;

namespace Orake.Tests;

/// <summary>The device-independent parts of the client's texture atlas.</summary>
public sealed class ClientGraphicsTests
{
    [Fact]
    public void Packer_fills_a_shelf_left_to_right_with_a_border_around_each_image()
    {
        var packer = new AtlasPacker(100);

        Assert.Equal((0, 0, 0), packer.Place(30, 10));
        Assert.Equal((0, 32, 0), packer.Place(30, 20)); // 30 + 2 border
        Assert.Equal((0, 64, 0), packer.Place(10, 5));
    }

    [Fact]
    public void Packer_starts_a_shelf_below_the_tallest_image_when_a_row_is_full()
    {
        var packer = new AtlasPacker(100);
        packer.Place(60, 10);
        packer.Place(20, 30); // shelf is now 32 tall

        Assert.Equal((0, 0, 32), packer.Place(40, 5));
    }

    [Fact]
    public void Packer_starts_a_new_page_when_the_page_is_full()
    {
        var packer = new AtlasPacker(100);
        packer.Place(98, 60);

        Assert.Equal((1, 0, 0), packer.Place(98, 60));
        Assert.Equal(2, packer.Pages);
    }

    [Fact]
    public void Packer_never_overlaps_images()
    {
        var packer = new AtlasPacker(256);
        var random = new Random(7);
        var placed = new List<(int Page, int X, int Y, int W, int H)>();
        for (var i = 0; i < 300; i++)
        {
            var (w, h) = (random.Next(1, 80), random.Next(1, 80));
            var (page, x, y) = packer.Place(w, h);
            Assert.True(x + w + 2 <= 256 && y + h + 2 <= 256, "image runs off its page");
            foreach (var other in placed.Where(p => p.Page == page))
            {
                var apart = x + w + 2 <= other.X || other.X + other.W + 2 <= x || y + h + 2 <= other.Y || other.Y + other.H + 2 <= y;
                Assert.True(apart, $"({x},{y}) {w}x{h} overlaps ({other.X},{other.Y}) {other.W}x{other.H}");
            }

            placed.Add((page, x, y, w, h));
        }
    }

    [Fact]
    public void Packer_refuses_an_image_bigger_than_a_page()
    {
        Assert.Throws<ArgumentException>(() => new AtlasPacker(100).Place(99, 10));
    }

    [Fact]
    public void Extrude_repeats_the_edge_pixels_around_the_image()
    {
        // 2x1 image: a red pixel then a blue one.
        byte[] image = [255, 0, 0, 255, 0, 0, 255, 255];

        var bordered = TextureAtlas.Extrude(image, 2, 1);

        // 4x3: every row is red, red, blue, blue.
        Assert.Equal(4 * 3 * 4, bordered.Length);
        for (var y = 0; y < 3; y++)
        {
            Assert.Equal((byte)255, bordered[((y * 4) + 0) * 4]); // left border: red
            Assert.Equal((byte)255, bordered[((y * 4) + 1) * 4]); // the red pixel
            Assert.Equal((byte)255, bordered[(((y * 4) + 2) * 4) + 2]); // the blue pixel
            Assert.Equal((byte)255, bordered[(((y * 4) + 3) * 4) + 2]); // right border: blue
        }
    }

    [Fact]
    public void Only_images_up_to_the_size_limit_go_on_atlas_pages()
    {
        Assert.True(TextureAtlas.Fits(TextureAtlas.MaxImageSize, TextureAtlas.MaxImageSize));
        Assert.False(TextureAtlas.Fits(TextureAtlas.MaxImageSize + 1, 10));
        Assert.False(TextureAtlas.Fits(448, 14400)); // a tall tileset
    }
}

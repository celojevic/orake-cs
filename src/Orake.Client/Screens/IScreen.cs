using Microsoft.Xna.Framework;

namespace Orake.Client.Screens;

public interface IScreen
{
    void Update(GameTime time);

    void Draw(GameTime time);
}

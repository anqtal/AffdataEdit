using UnityEngine;
using UnityEngine.UI;

namespace Arcade.Compose
{
    internal static class CoverLayout
    {
        internal static float HeightForWidth(float width, Vector2 source)
        {
            return source.x > 0 && source.y > 0 ? width * source.y / source.x : width;
        }

        internal static void SetSprite(Image image, Sprite sprite)
        {
            image.sprite = sprite;
            var rect = image.rectTransform;
            float height = HeightForWidth(rect.rect.width, sprite ? sprite.rect.size : Vector2.one);
            rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
        }
    }
}

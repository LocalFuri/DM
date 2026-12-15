namespace DM.Magic
{
  // Magic Footprints (Ya Bro Ros): sprite table for the view-edit preview
  // (ViewportLayoutEditor.Magic.cs draws them). Positions were measured from
  // DOS screenshots in the 224x136 viewport, top-left origin. Centre sprites
  // flip with the floor phase; side sprites never flip (the right-hand copy
  // is always the mirror). Index = depth - 1.
  public static class MagicFootprints
  {
    public const string ArtFolder = "Assets/Art/Spells/";

    public struct Sprite
    {
      public string File;
      public int Width, Height;
      public int LeftX, RightX, Y;
      public Sprite(string file, int w, int h, int leftX, int rightX, int y)
      { File = file; Width = w; Height = h; LeftX = leftX; RightX = rightX; Y = y; }
    }

    public static readonly Sprite[] Centre =
    {
      new Sprite("Footprints_F1_center_112x29", 112, 29, 56, 56, 91),
      new Sprite("Footprints_F2_center_78x15", 78, 15, 73, 73, 75),
      new Sprite("Footprints_F3_center_64x9", 64, 9, 80, 80, 65),
    };

    public static readonly Sprite[] Side =
    {
      new Sprite("Footprints_F1_side_56x27", 56, 27, 0, 168, 93),
      new Sprite("Footprints_F2_side_80x15", 80, 15, -9, 157, 75),
      new Sprite("Footprints_F3_side_96x9", 96, 9, 4, 125, 65),
    };
  }
}

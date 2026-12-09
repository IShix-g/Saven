namespace Saven.Internal.Rtl
{
    internal struct TashkeelLocation
    {
        public char Tashkeel { get; set; }
        public int Position { get; set; }

        public TashkeelLocation(TashkeelCharacters tashkeel, int position) : this()
        {
            Tashkeel = (char) tashkeel;
            Position = position;
        }
    }
}

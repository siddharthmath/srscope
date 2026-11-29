namespace SRScope.Protocol;

public static class SeqMath
{
    public static int Add(int a, int b, int space) => ((a + b) % space + space) % space;

    public static int Dist(int from, int to, int space) => ((to - from) % space + space) % space;

    public static bool InWindow(int seq, int start, int size, int space) => Dist(start, seq, space) < size;
}

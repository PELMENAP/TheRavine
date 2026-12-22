using System.Collections.Generic;

public static class RiveExtensions
{
    public static string ToRiveString(this object value)
    {
        return value switch
        {
            int i => i.ToString(),
            List<int> list => "[" + string.Join(", ", list) + "]",
            null => "null",
            _ => value.ToString()
        };
    }
}
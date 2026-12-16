namespace Orake.Common.Text;

public static class TypeNames
{
    /// <summary>
    /// A type's name without its namespace (<see cref="System.Reflection.MemberInfo.Name"/>, read from
    /// <see cref="Type.FullName"/> because the Player.IO code checker allows Type's own members only).
    /// </summary>
    public static string Short(Type type)
    {
        var name = type.FullName ?? type.ToString();
        var generic = name.IndexOf('[');
        if (generic >= 0)
        {
            name = name.Substring(0, generic);
        }

        return name.Substring(name.LastIndexOfAny(new[] { '.', '+' }) + 1);
    }
}

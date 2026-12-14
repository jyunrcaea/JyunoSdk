using System.Text;

namespace Jyuno.Build;

/// <summary>만든 코드의 이름 (jyuno build와 MSBuild 태스크가 함께 씀)</summary>
static class ScriptNames
{
    /// <summary>파일 이름으로 C# 클래스 이름 (글자와 숫자만, 숫자로 시작하지 않게)</summary>
    public static string ClassName(string name)
    {
        var sb = new StringBuilder();
        bool upper = true;
        foreach (char c in name)
        {
            if (char.IsLetterOrDigit(c) || c == '_')
            {
                sb.Append(upper ? char.ToUpperInvariant(c) : c);
                upper = false;
            }
            else
                upper = true;
        }
        if (sb.Length == 0 || char.IsDigit(sb[0]))
            sb.Insert(0 , "Script");
        return sb.ToString();
    }
}

namespace JyunoSdk.Analysis;

/// <summary>
/// 값의 대략적인 타입. 타입 검사는 Jyuno 컴파일러가 하고, 여기서는 점 뒤의 멤버(<c>p.Name</c>)를 찾을 만큼만 압니다. 모르면 null을 씁니다.
/// </summary>
/// <param name="Net">.NET 타입 (제네릭은 정의, 배열은 <see cref="Array"/>, 함수 값은 <see cref="Delegate"/>). 스크립트의 타입이면 null</param>
/// <param name="Script">스크립트의 class, struct, interface 또는 타입 매개변수</param>
sealed record TypeGuess(Type? Net , ScriptSymbol? Script = null)
{
    /// <summary>타입 인자 (배열은 원소, 함수 값은 매개변수들과 반환 타입). 모르는 것은 null</summary>
    public IReadOnlyList<TypeGuess?> Args { get; init; } = Array.Empty<TypeGuess?>();
    /// <summary>함수 값의 반환 타입이 void (<see cref="Args"/>는 매개변수만)</summary>
    public bool Action { get; init; }

    /// <summary>스크립트의 class, struct, interface</summary>
    public ScriptSymbol? ScriptType => Script is { IsType: true } ? Script : null;

    public static TypeGuess ArrayOf(TypeGuess? element) => new(typeof(Array)) { Args = new[] { element } };

    /// <summary>for로 돌거나 인덱스로 꺼낸 원소의 타입</summary>
    public TypeGuess? Element => Net == typeof(string) ? new TypeGuess(typeof(char)) : Net is not null && Net != typeof(Delegate) && Args.Count is 1 ? Args[0] : null;

    /// <summary>함수 값의 반환 타입</summary>
    public TypeGuess? Return => Net == typeof(Delegate) && !Action && Args.Count > 0 ? Args[^1] : null;

    public bool Equals(TypeGuess? other) => other is not null && Net == other.Net && Script == other.Script && Action == other.Action && Args.SequenceEqual(other.Args);
    public override int GetHashCode() => HashCode.Combine(Net , Script , Args.Count);
}

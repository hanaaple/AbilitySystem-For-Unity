using System;

namespace Core.Common
{
    /// <summary>서브클래스 선택 팝업에서 이 클래스가 들어갈 폴더 경로. '/'로 하위 폴더를 나눈다(예: "Character/Health"). 항목 이름은 항상 클래스 이름이다. 빈 경로면 최상위에, 속성을 안 붙이면 Default 폴더에 놓인다.</summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    public sealed class SubclassMenuAttribute : Attribute
    {
        public string Path { get; }

        public SubclassMenuAttribute(string path)
        {
            Path = path;
        }
    }
}

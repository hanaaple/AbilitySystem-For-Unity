using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;

namespace Core.Common.Editor
{
    /// <summary>에디터 드로어에서 되풀이되는 "고를 수 있는 서브클래스 열거"를 한 곳에 모은 헬퍼.</summary>
    public static class EditorTypeUtility
    {
        private static readonly Dictionary<Type, IReadOnlyList<Type>> Cache = new();
        private static readonly Dictionary<Type, MonoScript> ScriptCache = new();

        /// <summary>타입이 정의된 소스 스크립트(MonoScript)를 찾는다(못 찾으면 null). MonoScript.GetClass()는 파일명=클래스명인 최상위 클래스만 반환하므로 파일명≠클래스명이면 못 찾는다. 결과(null 포함)는 도메인 리로드까지 캐시.</summary>
        public static MonoScript FindScript(Type type)
        {
            if (type == null)
            {
                return null;
            }

            if (ScriptCache.TryGetValue(type, out MonoScript cached))
            {
                return cached;
            }

            MonoScript found = null;
            foreach (string guid in AssetDatabase.FindAssets($"{type.Name} t:script"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                MonoScript script = AssetDatabase.LoadAssetAtPath<MonoScript>(path);
                if (script != null && script.GetClass() == type)
                {
                    found = script;
                    break;
                }
            }

            ScriptCache[type] = found;
            return found;
        }

        /// <summary>baseType의 서브클래스 중 편집기에서 고를 수 있는 것(public·non-abstract·non-generic·무인자 생성자)을 이름순으로 반환. 도메인 리로드까지 캐시.</summary>
        public static IReadOnlyList<Type> GetConcreteSubclasses(Type baseType)
        {
            if (Cache.TryGetValue(baseType, out IReadOnlyList<Type> cached))
            {
                return cached;
            }

            IReadOnlyList<Type> types = TypeCache.GetTypesDerivedFrom(baseType)
                .Where(type => IsSelectable(type, false))
                .OrderBy(type => type.Name)
                .ToList();

            Cache[baseType] = types;
            return types;
        }

        /// <summary>
        /// <paramref name="filter"/>를 통과한 baseType의 서브클래스를 이름순으로 반환. filter가 null이면 <see cref="GetConcreteSubclasses"/>와 같다.
        /// 필터 인스턴스는 필드마다 달라 캐시하지 않는다 — 선택 팝업을 열 때만 부른다.
        /// </summary>
        public static IReadOnlyList<Type> GetFilteredSubclasses(Type baseType, SubclassFilterAttribute filter)
        {
            if (filter == null)
            {
                return GetConcreteSubclasses(baseType);
            }

            IEnumerable<Type> candidates = TypeCache.GetTypesDerivedFrom(baseType);
            if (filter.IncludeBaseType)
            {
                candidates = candidates.Prepend(baseType);
            }

            return candidates
                .Where(type => IsSelectable(type, filter.AllowAbstract))
                .Where(type => PassesFilter(type, filter))
                .OrderBy(type => type.Name)
                .ToList();
        }

        // private·internal 타입은 선언한 곳 안에서만 쓰라는 뜻이라 고를 대상에서 뺀다(셀프체크 안 테스트용 하위 클래스 등).
        // 추상이 아니면 공유 인스턴스·SerializeReference 인스턴스를 만들 수 있게 무인자 생성자가 있어야 한다.
        private static bool IsSelectable(Type type, bool allowAbstract)
        {
            if (!type.IsVisible || type.IsInterface || type.IsGenericType)
            {
                return false;
            }

            return type.IsAbstract ? allowAbstract : type.GetConstructor(Type.EmptyTypes) != null;
        }

        private static bool PassesFilter(Type type, SubclassFilterAttribute filter)
        {
            if (filter.MustImplement != null && !filter.MustImplement.All(required => required.IsAssignableFrom(type)))
            {
                return false;
            }

            if (filter.AllowedTypes != null && filter.AllowedTypes.Length > 0 && !filter.AllowedTypes.Any(allowed => allowed.IsAssignableFrom(type)))
            {
                return false;
            }

            if (filter.DisallowedTypes != null && filter.DisallowedTypes.Any(disallowed => disallowed.IsAssignableFrom(type)))
            {
                return false;
            }

            return filter.ExcludedTypes == null || !filter.ExcludedTypes.Contains(type);
        }
    }
}

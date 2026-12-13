# 투구 이닝 표기

`Soondot.Baseball.Statistics.InningsPitchedFormatter.Format(int totalOuts)`는 누적 아웃을 표시용 문자열로 바꾼다. 17아웃은 `5.2`(5이닝과 2아웃), 18아웃은 `6.0`이다. 점 뒤 숫자는 소수부가 아니므로 합계나 평균은 원본 아웃 수로 계산한다.

- 0부터 `int.MaxValue`까지 정수 나눗셈과 나머지만 사용한다. 반올림이나 보정 덧셈이 없어 최댓값도 `715827882.1`로 표시한다.
- 불변 문화권으로 두 정수를 변환하고 ASCII `.`으로 연결한다. 마지막 한 자리(0~2)는 생략하지 않는다.
- 음수는 계산 전에 `ArgumentOutOfRangeException`으로 거부한다(`ParamName = totalOuts`).
- Unity에는 `src`의 순수 C# 파일만 가져간다. 콘솔 테스트는 별도 실행한다.

## 로컬 검증

macOS에서 Unity 6000.6.12f1 내장 Mono를 사용한다. 저장소 루트에서 Bash로 실행한다.

```bash
(
  set -eu
  M=/Applications/Unity/Hub/Editor/6000.6.12f1/Unity.app/Contents/Resources/Scripting/MonoBleedingEdge
  d=$(mktemp -d "$PWD/.innings.XXXXXX")
  trap 'rm -f "$d/tests.exe"; rmdir "$d"' EXIT
  "$M/bin/mono" "$M/lib/mono/4.5/mcs.exe" -langversion:6 -checked+ -warnaserror+ \
    -out:"$d/tests.exe" src/Soondot.Baseball/Statistics/InningsPitchedFormatter.cs \
    tests/Soondot.Baseball.Tests/InningsPitchedFormatterTests.cs
  "$M/bin/mono" "$d/tests.exe"
)
```

`ko-KR`, `fr-FR` 각각에서 0~6, 17, 18, 최댓값 직전 두 값과 최댓값을 고정 문자열과 비교하고 -1, 최솟값의 예외를 검사한다. 성공 시 `PASS 28 cases (ko-KR, fr-FR)`와 종료 코드 0을 확인한다. 문화권 설정 실패, 불일치, 예외 누락 또는 0건 실행은 실패다. 이 검증은 원격 CI나 Unity Editor 및 iOS 실행을 대체하지 않는다.

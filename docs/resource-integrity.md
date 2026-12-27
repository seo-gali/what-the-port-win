# 리소스 무결성

외부에서 가져온 파일은 출처·식별자·경로·크기·SHA-256을 [기준 목록](../assets/resource-integrity.json)에 기록한다.
현재 앱은 실행 중 파일을 다운로드하지 않는다. 동봉한 Geist 폰트와 사이트 이미지 34개를 관리한다.
프로젝트가 만든 데모 이미지도 같은 목록으로 관리해 검증 없는 파일 추가를 막는다.

## 기준과 갱신

최초 기준은 기존에 승인한 Git 커밋 `fafcf69b84e381205ab1aec51af860a002c1a8cc`의 파일이다.
작업 파일이 해당 Git blob과 같은지 확인한 뒤 해시를 기록했다.
Geist는 OFL 배포본이지만 최초 도입 당시 upstream 커밋·배포처 체크섬은 복원하지 못했다.
저장소의 승인한 바이트를 고정한 것이며, 공식 배포처의 원본임을 새로 인증했다는 뜻은 아니다.

로컬에서 새로 만든 화면은 `source`에 생성 명령이나 테스트 파일을 적는다.
이때 `revision`과 `gitBlob`은 생성한 PNG의 Git 객체 ID이며, 파일 내용은 SHA-256으로 검증한다.

리소스를 교체할 때 출처·변경 내용·배포처 체크섬/서명을 먼저 확인한다.
리소스와 기준 목록을 함께 검토하고 갱신한다.
현재 파일을 읽어 기준 해시를 자동 덮어쓰는 명령이나 우회 옵션은 제공하지 않는다.

## 검증하는 곳

| 사용 지점 | 검사 |
|---|---|
| 일반·단일 EXE 빌드, 캐시 재사용, ZIP·사이트 준비 | 원본 전체 34개를 검사한 후 포함·복사. 누락·변조·미등록 파일은 중단. |
| 설치 | 원본과 복사할 빌드 폰트를 검사한 후 설치. |
| 일반 앱의 폰트 로드 | Core에 내장한 기준과 TTF 바이트를 대조한 후 WPF에 전달. |
| 단일 EXE의 폰트·OFL 열람 | 내장한 기준과 리소스 스트림을 검사한 후 폰트 파싱·라이선스 표시. |
| ZIP 검사 | 동봉 폰트·사용 문서 이미지의 해시·크기를 기준과 대조. |
| 브라우저 | HTML에 고정한 SRI로 JS·CSS·리소스 목록을 검사. 목록의 SHA-256과 일치한 이미지·폰트·OFL 다운로드 바이트만 사용. |
| 로컬 미리보기 | 관리 리소스를 요청할 때마다 검사하고 검사한 동일 버퍼를 응답. 변조 시 409. |

일반 앱이 읽지 않는 OFL 문서는 빌드·설치·ZIP 검사에서 검증한다.
이 환경에서는 새 C# 실행 파일이 프로젝트의 `.txt` 파일을 읽을 때 접근 거부가 재현됐다.
보안 제품의 원인은 확정하지 않았다. 앱의 폰트 검사는 사용하는 TTF에 적용하며 검사를 생략해 파일을 로드하지 않는다.

## 웹 준비와 검사

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/verify-resources.ps1
node scripts/test-resources.mjs
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/prepare-web-resources.ps1
```

웹 준비 명령은 원본 검사를 먼저 하고, 목록 복사와 프로젝트 JS·CSS의 SRI만 갱신한다.
폰트·이미지의 기준 해시는 바꾸지 않는다.
`.gitattributes`는 자산 바이트를 보존하고 SRI 대상 텍스트를 LF로 고정한다.
웹 변경 후 기존 `check-site.mjs`도 실행한다. 변조된 이미지·폰트·목록·JS·CSS 거부를 실제 Chrome에서 검사한다.

JavaScript가 꺼져 있으면 본문·탐색·다운로드와 기본 글꼴을 제공한다.
검증이 필요한 이미지·폰트와 직접 이미지 링크는 활성화하지 않는다.
가이드 스크린샷은 화면에 가까워지거나 키보드로 선택하면 내려받아 해시를 검증한다. 이미지는 검증 후 Blob URL로 표시하고, CSP는 같은 사이트의 검증 요청과 Blob 이미지 표시만 추가 허용한다.
실패하면 이미지를 대신 내려받지 않고 화면에 오류를 표시한다.

## 검증의 경계

Windows·.NET·사용자가 설치한 도구는 기존 플랫폼의 신뢰 경계다.
프로젝트가 새로 내려받은 리소스가 아니므로 개발 PC마다 다른 실행 파일 해시를 고정하지 않는다.
README 이미지를 표시하는 GitHub와 ZIP 문서를 여는 외부 프로그램에는 실행 시 검증 코드를 주입할 수 없다.
이 파일들은 저장소·패키지 준비 단계에서 검사한다.
본문 HTML·기준 목록까지 함께 바꾸는 공격이나 같은 사용자에 의한 검사 직후 파일 교체까지 막는 서명 체계는 아니다.
해시 일치는 악성코드 검사나 코드 서명을 대신하지 않는다.

기준: [브라우저 SRI](https://developer.mozilla.org/en-US/docs/Web/Security/Defenses/Subresource_Integrity), [FontFace의 버퍼 입력](https://developer.mozilla.org/en-US/docs/Web/API/FontFace/FontFace), [Geist 원본](https://github.com/vercel/geist-font).

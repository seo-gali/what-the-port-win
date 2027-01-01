# What the Port v{{VERSION}} 다운로드 확인

이 안내는 압축을 푼 앱과 함께 보관하세요. 파일 이름이 같아도 버전이나 SHA-256이 다르면 다른 파일입니다.

- [이 버전의 파일별 검사 기록](https://seo-gali.github.io/what-the-port-win/downloads/VIRUSTOTAL-{{VERSION}}.json)에서 ZIP과 내부 실행 파일의 SHA-256, 검사 시각과 업체별 판정을 확인할 수 있습니다. 이 링크는 해당 버전의 게시가 끝나면 열립니다.
- PowerShell에서 `Get-FileHash -Algorithm SHA256 -LiteralPath .\WhatThePort.exe`를 실행하고 결과를 기록의 `zip/WhatThePort.exe` 항목과 비교하세요. 단일 EXE의 해시는 다릅니다.
- 해시 일치는 파일의 동일성만 확인합니다. 보안 경고가 발생하면 실행을 멈추고 판정을 확인하세요. 보호 기능은 켜 두세요.

[사용 가이드](usage.md) · [변경 기록](CHANGELOG.md)

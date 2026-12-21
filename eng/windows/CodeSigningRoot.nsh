; Copyright (c) 2026 DaKang233.
; SPDX-License-Identifier: MIT

!define ROOT_SHA256 "94135C0CF2716E9F7371C9CAFCF9DE242E1267B293E25F58AB6C28F8787A900D"
!define ROOT_FILE "Dakang233-Root-CA.cer"

; $R0 is the caller-owned certificate store. $R1 is the DER certificate path.
; $R2 reports "missing", "added", "present" or "failed". $R3 must be "consent"
; to permit adding a missing certificate. Uses the 32-bit NSIS System plug-in.
Function CheckCodeSigningRoot
  StrCpy $R2 "failed"
  ; Read only a single binary certificate. Check the context that will be installed.
  System::Call 'crypt32::CryptQueryObject(i 1, w R1, i 2, i 2, i 0, p 0, p 0, p 0, p 0, p 0, *p .r1) i.r0'
  StrCmp $0 0 done
  System::Alloc 32
  Pop $2
  StrCmp $2 0 freeCert
  ; CERT_SHA256_HASH_PROP_ID and CRYPT_STRING_HEXRAW | CRYPT_STRING_NOCRLF
  System::Call 'crypt32::CertGetCertificateContextProperty(p r1, i 107, p r2, *i 32) i.r0'
  StrCmp $0 0 freeHash
  System::Call 'crypt32::CryptBinaryToStringW(p r2, i 32, i 0x4000000C, w .r3, *i 65) i.r0'
  StrCmp $0 0 freeHash
  StrCmp $3 "${ROOT_SHA256}" 0 freeHash

  ; CERT_FIND_EXISTING. Never replace or edit an existing trust decision.
  System::Call 'crypt32::CertFindCertificateInStore(p R0, i 1, i 0, i 0xD0000, p r1, p 0) p.r4'
  StrCmp $4 0 restrict
  System::Call 'crypt32::CertFreeCertificateContext(p r4)'
  StrCpy $R2 "present"
  Goto freeHash

  restrict:
  StrCmp $R3 "consent" +3
    StrCpy $R2 "missing"
    Goto freeHash
  ; Set a local EKU property on the new context before adding it. The root
  ; certificate itself remains unchanged. CERT_STORE_ADD_NEW copies the property.
  System::Call '*(&m24 "1.3.6.1.5.5.7.3.3") p.r5'
  System::Call '*(p r5) p.r6'
  System::Call '*(i 1, p r6) p.r7'
  System::Call 'crypt32::CertSetEnhancedKeyUsage(p r1, p r7) i.r0'
  System::Free $7
  System::Free $6
  System::Free $5
  StrCmp $0 0 freeHash
  System::Call 'crypt32::CertAddCertificateContextToStore(p R0, p r1, i 1, p 0) i.r0'
  StrCmp $0 0 freeHash
  StrCpy $R2 "added"

  freeHash:
  System::Free $2
  freeCert:
  System::Call 'crypt32::CertFreeCertificateContext(p r1)'
  done:
FunctionEnd

; Copyright (c) 2026 DaKang233.
; SPDX-License-Identifier: MIT

Unicode true
RequestExecutionLevel user
SilentInstall silent
OutFile "${TEST_EXE}"
!include "CodeSigningRoot.nsh"

Section
  ; CERT_STORE_PROV_MEMORY only. Never open a user or machine store in this test.
  SetErrorLevel 1
  System::Call 'crypt32::CertOpenStore(p 2,i 0,p 0,i 0,p 0) p.R0'
  StrCmp $R0 0 done
  SetErrorLevel 2
  StrCpy $R1 "${WRONG_CERT}"
  StrCpy $R3 "consent"
  Call CheckCodeSigningRoot
  StrCmp $R2 "failed" 0 close
  SetErrorLevel 3
  StrCpy $R1 "${ROOT_CERT}"
  StrCpy $R3 ""
  Call CheckCodeSigningRoot
  StrCmp $R2 "missing" 0 close
  System::Call 'crypt32::CertEnumCertificatesInStore(p R0, p 0) p.r1'
  StrCmp $1 0 0 close
  StrCpy $R3 "consent"
  Call CheckCodeSigningRoot
  StrCmp $R2 "added" 0 close
  SetErrorLevel 4
  StrCpy $R3 ""
  Call CheckCodeSigningRoot
  StrCmp $R2 "present" 0 close
  SetErrorLevel 5
  System::Call 'crypt32::CertEnumCertificatesInStore(p R0, p 0) p.r1'
  StrCmp $1 0 close
  SetErrorLevel 6
  ; Read CERT_ENHKEY_USAGE_PROP_ID from the stored context, exactly one code signing OID.
  System::Alloc 12
  Pop $2
  System::Call 'crypt32::CertGetCertificateContextProperty(p r1, i 9, p r2, *i 12) i.r0'
  StrCmp $0 0 free
  SetErrorLevel 7
  System::Call 'crypt32::CryptBinaryToStringW(p r2, i 12, i 0x4000000C, w .r3, *i 25) i.r0'
  StrCmp $0 0 free
  SetErrorLevel 8
  StrCmp $3 "300A06082B06010505070303" 0 free
  SetErrorLevel 0
  free:
  System::Free $2
  System::Call 'crypt32::CertFreeCertificateContext(p r1)'
  close:
  System::Call 'crypt32::CertCloseStore(p R0, i 0)'
  done:
SectionEnd

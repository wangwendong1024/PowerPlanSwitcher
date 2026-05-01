# Windows Code Signing

The installer shows `Unknown publisher` because the MSI and EXE are not Authenticode signed. Setting `Manufacturer`, `Authors`, or `Company` metadata does not remove that warning.

## What changed

- The application `Company`, `Authors`, and MSI `Manufacturer` values now come from `AppPublisherName`.
- `Build-Installer.ps1` can sign the published app EXE, the MSI, and the iExpress bootstrap EXE.
- `scripts\Sign-Binary.ps1` can sign an existing file such as `Setup\bin\Release\PowerPlanSwitcher.msi`.

## Personal developer reality

If you want Windows to show your own name instead of `Unknown publisher` on other machines, you need a trusted code-signing certificate issued to your personal legal name.

- For public distribution: buy an OV or EV code-signing certificate from a trusted CA.
- For local or internal testing only: a self-signed certificate works only after the target machine trusts that certificate.

## Generate a repo-local self-signed certificate

The script below creates a self-signed code-signing certificate in the project folder:

- PFX: `.\certs\PowerPlanSwitcher-code-signing.pfx`
- CER: `.\certs\PowerPlanSwitcher-code-signing.cer`
- Default validity: 40 years

If you run it on April 30, 2026, a 40-year certificate expires on April 30, 2066.

```powershell
.\scripts\New-CodeSigningCertificate.ps1 `
  -PublisherName "Your Legal Name" `
  -Password "your-password" `
  -ValidYears 40
```

## Build a signed installer

If the repo-local `.\certs\PowerPlanSwitcher-code-signing.pfx` exists, you no longer need to pass `-SigningCertificatePath`:

```powershell
.\Build-Installer.ps1 `
  -Configuration Release `
  -PublisherName "Your Legal Name" `
  -SignOutput `
  -SigningCertificatePassword "your-password"
```

You can still use a custom PFX path when needed:

```powershell
.\Build-Installer.ps1 `
  -Configuration Release `
  -PublisherName "Your Legal Name" `
  -SignOutput `
  -SigningCertificatePath "C:\certs\your-cert.pfx" `
  -SigningCertificatePassword "your-password"
```

Use a certificate already installed in the Windows certificate store:

```powershell
.\Build-Installer.ps1 `
  -Configuration Release `
  -PublisherName "Your Legal Name" `
  -SignOutput `
  -SigningCertificateThumbprint "0123456789ABCDEF0123456789ABCDEF01234567"
```

Optional environment variables:

- `PSS_APP_PUBLISHER`
- `PSS_SIGN_CERT_PATH`
- `PSS_SIGN_CERT_PASSWORD`
- `PSS_SIGN_CERT_THUMBPRINT`
- `PSS_SIGN_CERT_SUBJECT`
- `PSS_TIMESTAMP_URL`

## Sign an existing MSI directly

```powershell
.\scripts\Sign-Binary.ps1 `
  -FilePath ".\Setup\bin\Release\PowerPlanSwitcher.msi" `
  -CertificatePassword "your-password"
```

If `-CertificatePath` is omitted, the script also defaults to `.\certs\PowerPlanSwitcher-code-signing.pfx`.

## Verify the result

```powershell
Get-AuthenticodeSignature .\Setup\bin\Release\PowerPlanSwitcher.msi | Format-List Status,SignerCertificate
```

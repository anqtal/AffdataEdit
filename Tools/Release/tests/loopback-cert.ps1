param([Parameter(Mandatory)][string]$Work)
$ErrorActionPreference = 'Stop'
$rsa = [Security.Cryptography.RSA]::Create(2048)
try {
    $req = [Security.Cryptography.X509Certificates.CertificateRequest]::new(
        'CN=localhost', $rsa, [Security.Cryptography.HashAlgorithmName]::SHA256, [Security.Cryptography.RSASignaturePadding]::Pkcs1)
    $san = [Security.Cryptography.X509Certificates.SubjectAlternativeNameBuilder]::new()
    $san.AddIpAddress([Net.IPAddress]::Loopback)
    $req.CertificateExtensions.Add($san.Build())
    $req.CertificateExtensions.Add([Security.Cryptography.X509Certificates.X509BasicConstraintsExtension]::new($false,$false,0,$true))
    $oids = [Security.Cryptography.OidCollection]::new()
    $null = $oids.Add([Security.Cryptography.Oid]::new('1.3.6.1.5.5.7.3.1'))
    $req.CertificateExtensions.Add([Security.Cryptography.X509Certificates.X509EnhancedKeyUsageExtension]::new($oids,$true))
    $cert = $req.CreateSelfSigned([DateTimeOffset]::Now.AddMinutes(-3),[DateTimeOffset]::Now.AddHours(1))
    try {
        [IO.File]::WriteAllBytes((Join-Path $Work 'leaf.cer'), $cert.RawData)
        [IO.File]::WriteAllText((Join-Path $Work 'leaf.pem'), $cert.ExportCertificatePem())
        [IO.File]::WriteAllText((Join-Path $Work 'key.pem'), $rsa.ExportPkcs8PrivateKeyPem())
        [IO.File]::WriteAllText((Join-Path $Work 'thumb.txt'), $cert.Thumbprint)
    } finally { $cert.Dispose() }
} finally { $rsa.Dispose() }

namespace RabbidLab.Server;

/// <summary>the script behind Set up manually, does what Connect does on their own computer. PowerShell 5.1 and no modules</summary>
public static class CloudScript
{
    /// <summary>certificate is the public half</summary>
    public static string Text(string name, string certificate) => Script
        .Replace("{NAME}", name.Replace("'", "''"))
        .Replace("{CERTIFICATE}", certificate)
        .Replace("{PERMISSIONS}", string.Join(", ", MicrosoftCloud.GraphPermissions.Select(permission => $"'{permission}'")))
        .Replace("{CLIENT}", MicrosoftCloud.SignInClient)
        .Replace("{ROLE}", MicrosoftCloud.GlobalReader)
        .Replace("{ROLENAME}", MicrosoftCloud.RoleName)
        .Replace("{READER}", MicrosoftCloud.AzureReader)
        .ReplaceLineEndings("\r\n");

    private const string Script = """
        # Makes the app registration that {NAME} reads Microsoft cloud with. Read it, then run it in PowerShell.
        # Sign in as a Privileged Role Administrator or a Global Administrator. Nothing is installed and nothing is saved.
        $ErrorActionPreference = 'Stop'
        $name = '{NAME}'
        $certificate = '{CERTIFICATE}'
        $permissions = {PERMISSIONS}

        # 1. Sign in at Microsoft in your browser. The answer comes back to this computer only.
        $client = '{CLIENT}'   # Microsoft's own Azure CLI
        $login = 'https://login.microsoftonline.com/organizations/oauth2/v2.0'

        $free = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
        $free.Start()
        $port = $free.LocalEndpoint.Port
        $free.Stop()

        $url64 = { param($bytes) [Convert]::ToBase64String($bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_') }
        $random = [Security.Cryptography.RandomNumberGenerator]::Create()
        $bytes = [byte[]]::new(32)
        $random.GetBytes($bytes)
        $verifier = & $url64 $bytes
        $random.GetBytes($bytes)
        $state = & $url64 $bytes
        $challenge = & $url64 ([Security.Cryptography.SHA256]::Create().ComputeHash([Text.Encoding]::ASCII.GetBytes($verifier)))

        $listener = [Net.HttpListener]::new()
        $listener.Prefixes.Add("http://localhost:$port/")
        $listener.Start()
        Start-Process ("$login/authorize?client_id=$client&response_type=code&redirect_uri=http%3A%2F%2Flocalhost%3A$port" +
            "&scope=https%3A%2F%2Fgraph.microsoft.com%2F.default%20offline_access&state=$state" +
            "&code_challenge=$challenge&code_challenge_method=S256&prompt=select_account")
        'Waiting for you to sign in at Microsoft, in your browser...'
        $back = $listener.GetContext()
        $code = $back.Request.QueryString['code']
        $came = $back.Request.QueryString['state']
        $why = $back.Request.QueryString['error_description']
        $page = [Text.Encoding]::UTF8.GetBytes('<p style="font:16px Segoe UI">Go back to PowerShell. You can close this window.</p>')
        $back.Response.ContentType = 'text/html'
        $back.Response.OutputStream.Write($page, 0, $page.Length)
        $back.Response.Close()
        $listener.Stop()
        if ($came -ne $state -or -not $code) { throw "The sign-in did not finish. $why" }

        $signedIn = Invoke-RestMethod -Method Post "$login/token" -Body @{
            client_id = $client
            grant_type = 'authorization_code'
            code = $code
            redirect_uri = "http://localhost:$port"
            code_verifier = $verifier
        }
        $me = @{ Authorization = "Bearer $($signedIn.access_token)" }
        function Graph($method, $path, $body) {
            $send = @{ Method = $method; Uri = "https://graph.microsoft.com/v1.0/$path"; Headers = $me }
            if ($body) {
                $send.ContentType = 'application/json'
                $send.Body = $body | ConvertTo-Json -Depth 8
            }
            Invoke-RestMethod @send
        }

        # 2. The app registration, with the public half of the certificate. The private half never leaves the Rabbid Lab server.
        $graphId = '00000003-0000-0000-c000-000000000000'
        $exchangeId = '00000002-0000-0ff1-ce00-000000000000'
        $graph = (Graph Get "servicePrincipals?`$filter=appId eq '$graphId'&`$select=id,appRoles").value[0]
        $exchange = (Graph Get "servicePrincipals?`$filter=appId eq '$exchangeId'&`$select=id,appRoles").value[0]
        $roles = @($graph.appRoles | Where-Object { $permissions -contains $_.value })
        $manage = $exchange.appRoles | Where-Object { $_.value -eq 'Exchange.ManageAsApp' }
        $access = @(@{ resourceAppId = $graphId; resourceAccess = @($roles | ForEach-Object { @{ id = $_.id; type = 'Role' } }) })
        if ($manage) {
            $access += @{ resourceAppId = $exchangeId; resourceAccess = @(@{ id = $manage.id; type = 'Role' }) }
        }
        $app = Graph Post 'applications' @{
            displayName = $name
            signInAudience = 'AzureADMyOrg'
            requiredResourceAccess = $access
            notes = "Made with the script from $name. Disconnecting there deletes it."
            keyCredentials = @(@{ type = 'AsymmetricX509Cert'; usage = 'Verify'; key = $certificate; displayName = $name })
        }
        $sp = Graph Post 'servicePrincipals' @{ appId = $app.appId }

        # It owns itself, so it can delete itself when you disconnect, and nothing else.
        $itself = "https://graph.microsoft.com/v1.0/directoryObjects/$($sp.id)"
        Graph Post "applications/$($app.id)/owners/`$ref" @{ '@odata.id' = $itself } | Out-Null
        "Made the app registration $name."

        # 3. Its permissions, all read only, and the {ROLENAME} role, which is how an app reads Exchange.
        function Grant($to, $role) {
            $grant = @{ principalId = $sp.id; resourceId = $to.id; appRoleId = $role.id }
            Graph Post "servicePrincipals/$($to.id)/appRoleAssignedTo" $grant | Out-Null
        }
        foreach ($role in $roles) { Grant $graph $role }
        if ($manage) { Grant $exchange $manage }
        $assignment = @{ principalId = $sp.id; roleDefinitionId = '{ROLE}'; directoryScopeId = '/' }
        Graph Post 'roleManagement/directory/roleAssignments' $assignment | Out-Null
        "Gave it $($roles.Count) Microsoft Graph permissions, Exchange and the {ROLENAME} role."

        # 4. Reader on the Azure subscriptions you can give access to. Leave this part out to keep Azure out of it.
        $azure = 'https://management.azure.com'
        try {
            $token = Invoke-RestMethod -Method Post "$login/token" -Body @{
                client_id = $client
                grant_type = 'refresh_token'
                refresh_token = $signedIn.refresh_token
                scope = "$azure/.default"
            }
            $arm = @{ Authorization = "Bearer $($token.access_token)" }
            foreach ($sub in (Invoke-RestMethod "$azure/subscriptions?api-version=2022-12-01" -Headers $arm).value) {
                $at = "/subscriptions/$($sub.subscriptionId)/providers/Microsoft.Authorization"
                $give = @{
                    Method = 'Put'
                    Uri = "$azure$at/roleAssignments/$([guid]::NewGuid())?api-version=2022-04-01"
                    Headers = $arm
                    ContentType = 'application/json'
                    Body = @{
                        properties = @{
                            roleDefinitionId = "$at/roleDefinitions/{READER}"
                            principalId = $sp.id
                            principalType = 'ServicePrincipal'
                        }
                    } | ConvertTo-Json
                }
                try {
                    Invoke-RestMethod @give | Out-Null
                    "Azure: Reader on $($sub.displayName)."
                }
                catch { "Azure: no access to $($sub.displayName). Give the app Reader there yourself, under Access control (IAM)." }
            }
        }
        catch { "Azure: left out ($($_.Exception.Message))." }

        # 5. The two IDs to paste into Rabbid Lab.
        ''
        "Tenant ID: $((Graph Get 'organization?$select=id').value[0].id)"
        "App ID:    $($app.appId)"
        """;
}

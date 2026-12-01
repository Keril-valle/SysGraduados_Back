param([string]$Api = 'http://localhost:5158', [ValidateRange(2,1000)][int]$Repeticiones = 30)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Net.Http
$cliente = [System.Net.Http.HttpClient]::new()
$rutas = @('resumen', 'distribucion/anio', 'distribucion/campus', 'distribucion/grado',
    'distribucion/carrera', 'distribucion/sexo', 'distribucion/pais', 'distribucion/titulo',
    'comparacion-anual?fechaCorte=2026-06-29', 'cruces/anio-grado', 'cruces/campus-sexo', 'cruces/carrera-campus')
try {
    foreach ($ruta in $rutas) {
        $uri = "$Api/api/estadisticas/$ruta"
        $referencia = $cliente.GetStringAsync($uri).GetAwaiter().GetResult()
        $tiempos = foreach ($i in 1..$Repeticiones) {
            $reloj = [Diagnostics.Stopwatch]::StartNew()
            $respuesta = $cliente.GetStringAsync($uri).GetAwaiter().GetResult()
            $reloj.Stop()
            if ($respuesta -cne $referencia) { throw "Respuesta variable en $ruta" }
            $reloj.Elapsed.TotalMilliseconds
        }
        $orden = @($tiempos | Sort-Object)
        $mediana = ($orden[[int][math]::Floor(($Repeticiones-1)/2)] + $orden[[int][math]::Floor($Repeticiones/2)]) / 2
        [pscustomobject]@{Ruta=$ruta; MedianaMs=[math]::Round($mediana,2);
            P95Ms=[math]::Round($orden[[int][math]::Ceiling(.95*$Repeticiones)-1],2)}
    }
} finally { $cliente.Dispose() }

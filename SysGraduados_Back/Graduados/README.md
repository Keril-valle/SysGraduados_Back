# Registro manual de graduados

Enviar `POST /api/graduados` con la sesión Admin, el encabezado `X-CSRF-TOKEN` y `Content-Type: application/json`. El alta inicial también utiliza `Etl:TipoIdentificacion`. Consultá la [guía de acceso](../Seguridad/README.md) y los [ejemplos HTTP](../SysGraduados_Back.http).

- Enviar `persona` para un expediente nuevo. Indicar la cédula, el nombre y el primer apellido. La API valida los contactos opcionales y conserva los ceros iniciales de la cédula.
- Enviar `idPersona` para agregar títulos a un expediente existente. La API conserva sus datos y contactos.
- En ambos modos, enviar de una a veinte titulaciones con el código de oferta del catálogo y la fecha de juramentación en formato `AAAA-MM-DD`. El código determina la sede.

Si se confirma toda la solicitud, la API devuelve 201 con `idPersona`, `personaCreada` e `idsTitulaciones`. Un 400 señala los campos que requieren corrección. Un 409 con `persona_existente` devuelve el ID para que el operador verifique el expediente antes de anexar títulos. Un 409 con `titulacion_existente` indica qué elemento coincide con un evento registrado. Cualquier conflicto revierte la solicitud completa.

## Verificación

La suite de regresión ejecutó 43 pruebas, con el histórico en solo lectura y SQL Server temporal. El E2E confirmó que el alta modifica los conteos del resumen, aparece con su sede en el buscador y conserva los datos importados al adjuntar otra titulación. Las pruebas de escritura cubren concurrencia, reenvío, cancelación antes de confirmar y fallo en la segunda inserción.

## Rendimiento

Medición de referencia anterior a la sesión Admin, del 30 de noviembre de 2026. Se usó Windows 10.0.26200 con 22 CPU lógicas, .NET 10.0.15 Release, Kestrel local y SQL Server LocalDB 17.0.4025.3. Se partió de 4.420 personas y 5.986 titulaciones sintéticas. Cada fila representa 10 solicitudes de calentamiento y 100 medidas. La medición vigente del flujo autenticado está en la [guía de acceso](../Seguridad/README.md).

| Escenario | Concurrencia | p50 (ms) | p95 (ms) | Máx. (ms) | Solicitudes/s | 201 | 409 |
|---|---:|---:|---:|---:|---:|---:|---:|
| Persona nueva, 1 título | 1 | 5,61 | 9,79 | 21,56 | 161,7 | 100 | 0 |
| Persona existente, 1 título | 1 | 4,18 | 5,40 | 27,03 | 218,5 | 100 | 0 |
| Persona nueva, 20 títulos | 1 | 25,45 | 39,39 | 65,86 | 36,9 | 100 | 0 |
| Titulación duplicada | 1 | 3,68 | 6,14 | 11,77 | 256,0 | 0 | 100 |
| Persona nueva, 1 título | 8 | 22,10 | 26,75 | 52,04 | 359,5 | 100 | 0 |
| Persona existente, 1 título | 8 | 10,24 | 16,07 | 17,45 | 751,6 | 100 | 0 |
| Persona nueva, 20 títulos | 8 | 187,94 | 244,50 | 261,66 | 42,8 | 100 | 0 |
| Titulación duplicada | 8 | 5,35 | 7,08 | 7,75 | 1.414,9 | 0 | 100 |

Todos los estados HTTP coincidieron con lo esperado. La carrera dirigida de ocho solicitudes sobre la misma cédula produjo un alta y siete conflictos. La base de prueba terminó con los conteos esperados de 4.861 personas y 10.827 titulaciones, y el control de duplicados devolvió cero. Se cumplieron los presupuestos de p95 serial de 250 ms para un título y 500 ms para veinte. Se usaron los índices existentes.

Para repetir la medición, configurar `ETL_TEST_SQL` con la cadena de una instancia de desarrollo y `ETL_TEST_SCRIPTS` con la carpeta `database` del repositorio de BD. El medidor inicia Kestrel en un puerto local temporal y crea su propia base sintética. Desde el repositorio del backend, ejecutar:

```powershell
$env:ALTA_MEDIR = '1'
dotnet test -c Release --filter FullyQualifiedName~MedicionAltaTests --logger 'console;verbosity=detailed'
```

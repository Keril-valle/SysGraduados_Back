# Estadísticas de graduación

El controlador EstadisticasController delega las lecturas a ConsultasEstadisticas. Dapper usa la conexión Graduados y la vista dbo.estadistica_titulacion_vigente de SysGraduados_bd.

## Endpoints

- `GET /api/estadisticas/personas-por-titulaciones` acepta los filtros del resumen. Cada grupo indica cuántas personas tienen exactamente esa cantidad de titulaciones vigentes dentro del filtro. La suma de personas coincide con el resumen. La suma de personas multiplicadas por titulaciones por persona coincide con el total de titulaciones.
- `GET /api/importaciones/graduados/{id}/conciliacion` requiere el token Bearer de operador y la migración `009_conciliacion_graduados.sql`. Informa las filas originales de ese lote por año y grado de origen, las rechazadas, las titulaciones vigentes distintas vinculadas y la diferencia ODS menos filas Excel. Un vínculo repetido al mismo evento cuenta una sola vez dentro del grupo.
- La referencia es la fotografía 2010–2025 de la hoja `GRADUADOS_POR_GRADO` de Dirección Académica (5.779 en total). Cada lote se contrasta con todo ese histórico, incluso si contiene solo correcciones o un subconjunto. Para evaluar la cobertura institucional, usá el lote consolidado. El informe incluye grupos exclusivos del ODS y devuelve referencia y diferencia nulas para años o grados sin cobertura. Una nueva edición del ODS requiere actualizar la referencia de la BD.

- GET /api/estadisticas/resumen devuelve titulaciones y personasGraduadas.
- GET /api/estadisticas/distribucion/{dimension} devuelve clave, etiqueta, titulaciones y personasGraduadas por grupo. Las dimensiones son anio, campus, grado, carrera, sexo y pais.
- Ambos aceptan anioDesde, anioHasta, codigoUnidad, idGrado, idCarrera, sexo y codigoPais. El intervalo de años es inclusivo.
- El total cuenta personas distintas dentro del filtro completo. El desglose cuenta personas distintas dentro de cada grupo.

Aplicá las migraciones 006 y 007 en la base ya inicializada. En Development, la API usa SysGraduados de (localdb)\MSSQLLocalDB por defecto. Configurá ConnectionStrings__Graduados si usás otra instancia de SQL Server. Los endpoints de estadísticas son públicos y devuelven únicamente datos agregados. La configuración de desarrollo habilita el contrato en /openapi/v1.json.

Ejemplo de filtro por Nicoya para 2022.

    GET /api/estadisticas/resumen?anioDesde=2022&anioHasta=2022&codigoUnidad=1602

## Medición local

Se midieron 30 respuestas por ruta después de una solicitud de calentamiento. Los tiempos incluyen la petición HTTP por loopback, el acceso a LocalDB y la serialización. El resumen devuelve 5.986 titulaciones y 4.420 personas. Nicoya en 2022 devuelve 224 titulaciones y 222 personas.

| Consulta | Mediana (ms) | p95 (ms) |
|---|---:|---:|
| Resumen histórico | 8,28 | 11,00 |
| Desglose anual | 7,66 | 9,58 |
| Resumen de Nicoya en 2022 | 5,15 | 6,68 |
| Desglose por campus en 2022 | 6,03 | 8,80 |
| Desglose por grado | 29,45 | 42,23 |
| Desglose por carrera | 26,06 | 30,60 |
| Desglose por sexo | 21,91 | 33,44 |
| Desglose por país | 23,63 | 44,26 |

Ejecutá dotnet test en la raíz del backend. Las variables ETL_TEST_SQL y ETL_TEST_SCRIPTS habilitan el E2E con una base desechable. La prueba instala las migraciones y verifica agregados, filtros, orden por año, respuestas vacías y acceso público a los agregados, además de la protección de la carga del Excel. ETL_TEST_XLSX habilita la lectura del histórico en el mismo conjunto de pruebas.

## Título, comparación interanual y cruces

Aplicá también la migración `008_titulo_estadisticas.sql` del repositorio de BD antes de iniciar esta versión. La vista conserva la selección de titulaciones vigentes e incorpora el título de cada oferta. SQL Server agrupa por claves del catálogo y Dapper materializa los resultados.

| Ruta GET | Resultado |
|---|---|
| `/api/estadisticas/distribucion/titulo` | Ranking de títulos por número de titulaciones con los filtros habituales. La clave corresponde a id_titulo. |
| `/api/estadisticas/comparacion-anual?fechaCorte=2026-06-29` | Titulaciones y personas distintas desde enero hasta ese día inclusive y hasta el día equivalente del año anterior. Incluye cambios absolutos y porcentuales. |
| `/api/estadisticas/cruces/anio-grado` | Cada fila corresponde a un año, con una celda por grado observado. |
| `/api/estadisticas/cruces/campus-sexo` | Composición por sexo dentro de cada campus. |
| `/api/estadisticas/cruces/carrera-campus` | Distribución por campus dentro de cada carrera. |

En la comparación, indicá la fecha de corte en formato ISO y omití los filtros de año. Los filtros de campus, grado, carrera, sexo y país aplican por igual a ambos períodos. El 29 de febrero se compara con el 28 de febrero del año anterior. Un período vacío devuelve conteos cero. El porcentaje de cambio usa el período anterior como base y devuelve null cuando esa base es cero. La fecha es un límite solicitado: verificá la cobertura de la fuente antes de interpretar un cambio.

Cada celda del cruce informa claves, etiquetas, titulaciones, personas distintas, total de titulaciones de su fila y porcentaje dentro de esa fila, redondeado a dos decimales. Los filtros se aplican antes de calcular el denominador. Para obtener personas distintas en todo el período usá el resumen.

Para repetir la medición con la API iniciada en el puerto de desarrollo, ejecutá desde la carpeta del proyecto:

    .\Estadisticas\Medir-Api.ps1

El script calienta cada ruta y toma 30 muestras secuenciales sobre una conexión HTTP reutilizada. Verifica que cada respuesta coincida con la de calentamiento.

### Medición del 29 de noviembre de 2026

API Release sobre loopback, LocalDB, 5.986 titulaciones vigentes y 4.420 personas. Una solicitud de calentamiento seguida de 30 por ruta. Sin filtros salvo el corte de la comparación. Los valores incluyen transporte, SQL y serialización.

| Ruta (prefijo /api/estadisticas/) | Mediana ms | p95 ms |
|---|---:|---:|
| resumen | 14,15 | 18,39 |
| distribucion/anio | 13,01 | 15,86 |
| distribucion/campus | 47,74 | 55,04 |
| distribucion/grado | 48,04 | 53,90 |
| distribucion/carrera | 48,99 | 55,04 |
| distribucion/sexo | 16,93 | 19,25 |
| distribucion/pais | 40,68 | 43,33 |
| distribucion/titulo | 47,60 | 52,58 |
| comparacion-anual?fechaCorte=2026-06-29 | 3,24 | 5,60 |
| cruces/anio-grado | 53,79 | 60,57 |
| cruces/campus-sexo | 33,68 | 38,28 |
| cruces/carrera-campus | 56,17 | 62,20 |

Las etiquetas de catálogo se consultan después de agrupar por clave. En una corrida previa, el desglose por sexo esperó memoria (RESOURCE_SEMAPHORE) y registró un p95 de 24.880 ms. La versión final cuenta eventos por persona antes de agrupar por sexo y usa el mismo criterio por persona y campus en el cruce. La carga del equipo afecta la comparación entre corridas.

Con el índice existente, SQL Server registró 9 lecturas lógicas de titulacion al contrastar los dos períodos hasta el 29 de junio. La consulta de control del ranking histórico registró 31 lecturas de titulacion. Se conservó el índice de estado y fecha. Revisar con el volumen esperado y carga concurrente si cambian los tiempos.

Al corte del 29 de junio: 362 titulaciones y 353 personas en 2026, frente a 314 y 307 en 2025. El ranking histórico empieza con Bachillerato en Administración (1.214), Diplomado en Programación de Aplicaciones Informáticas (666) e Ingeniería en Sistemas de Información con grado de Bachillerato (613).

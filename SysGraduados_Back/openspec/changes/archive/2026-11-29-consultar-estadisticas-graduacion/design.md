## Context

La API .NET 10 usa controladores y SqlClient para el ETL. El documento de arquitectura propone CQRS simplificado con Dapper en las lecturas estadísticas.

## Decisions

Crear el módulo Estadisticas y un controlador de solo lectura. Inyectar el manejador de consultas y abrir una SqlConnection por petición usando ConnectionStrings:Graduados. Usar Dapper con parámetros y cancelación. Leer de la vista del repo BD. El mapa cerrado de dimensiones selecciona columnas SQL conocidas.

GET /api/estadisticas/resumen devuelve {titulaciones, personasGraduadas}. GET /api/estadisticas/distribucion/{dimension} devuelve grupos {clave, etiqueta, titulaciones, personasGraduadas}. Admitir anio, campus, grado, carrera, sexo y pais. Ambos aceptan anioDesde, anioHasta, codigoUnidad, idGrado, idCarrera, sexo y codigoPais con la misma semántica. Validar años de 1 a 9998 inclusive; aplicar fin exclusivo al construir el año siguiente. Ordenar año ascendente y las demás dimensiones por titulaciones descendentes y clave. Acceso público a los agregados. La carga y la revisión de registros conservan sus permisos. Registrar duración sin documentos ni datos de contacto.

## Risks / Trade-offs

VIGENTE es el criterio propuesto para la prueba interna. El catálogo de carreras es provisional y hay filas históricas rechazadas. Evitar interpretar estos cortes como cifras oficiales. Medir latencia HTTP separada del tiempo SQL.

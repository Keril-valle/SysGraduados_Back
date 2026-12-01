## Context
La vista de vigentes relaciona eventos con la oferta académica. La clave de título identifica el mismo título entre sedes.
## Decisions
Exponer id y descripción del título con migración incremental. Agrupar y contar en SQL Server. Reutilizar filtros parametrizados y cancelar con el token HTTP. Usar intervalos de fechas semiabiertos y comparar contra el mismo día del año previo (28 de febrero para corte bisiesto). El cliente especifica el corte y debe verificar cobertura del archivo.
## Risks
Los porcentajes con base cero son indefinidos. Una persona puede pertenecer a varias celdas. Las matrices solo incluyen celdas observadas. Medir antes de indexar.

# estadisticas-graduacion Specification

## Purpose

Consultar estadísticas agregadas del sistema de graduados con filtros reproducibles y conteos verificables.

## Requirements

### Requirement: Resumen filtrado
El sistema SHALL cumplir el criterio observable siguiente.

#### Scenario: Resumen filtrado
- **WHEN** el operador pide un período y un campus válidos
- **THEN** la respuesta contiene titulaciones y personas distintas para la intersección de filtros.

### Requirement: Distribuciones
El sistema SHALL cumplir el criterio observable siguiente.

#### Scenario: Distribuciones
- **WHEN** el operador pide una dimensión admitida
- **THEN** cada grupo devuelve clave, etiqueta, titulaciones y personas distintas, ordenados de manera estable.

### Requirement: Entrada inválida
El sistema SHALL cumplir el criterio observable siguiente.

#### Scenario: Entrada inválida
- **WHEN** el año inicial supera al final o la dimensión es desconocida
- **THEN** la API devuelve HTTP 400.

### Requirement: Sin coincidencias
El sistema SHALL cumplir el criterio observable siguiente.

#### Scenario: Sin coincidencias
- **WHEN** los filtros válidos producen cero filas
- **THEN** el resumen devuelve ceros y la distribución una lista vacía.

### Requirement: Acceso
El sistema SHALL cumplir el criterio observable siguiente.

#### Scenario: Acceso
- **WHEN** una persona consulta el resumen o la distribución sin autenticarse
- **THEN** la API devuelve exclusivamente cifras agregadas para filtros válidos.

### Requirement: Ranking por título
La distribución SHALL agrupar titulaciones vigentes por título académico.
#### Scenario: Ofertas compartidas
- **WHEN** dos campus ofrecen el mismo título y ambos pasan los filtros
- **THEN** el ranking incluye un grupo con sus eventos y personas distintas, en orden descendente de eventos.

### Requirement: Comparación interanual
La API SHALL comparar desde enero hasta la fecha de corte inclusiva contra el período equivalente del año anterior.
#### Scenario: Período previo vacío
- **WHEN** no existen titulaciones previas para los filtros
- **THEN** devuelve cero previo, diferencia absoluta y cambio porcentual nulo.
#### Scenario: Corte inválido
- **WHEN** se omite el corte o se combina con un intervalo de años
- **THEN** responde 400.

### Requirement: Titulaciones por persona
La API SHALL agrupar personas por la cantidad exacta de eventos vigentes que cumplen los filtros.
#### Scenario: Una persona en varios eventos
- **WHEN** una persona tiene dos titulaciones en el período
- **THEN** aparece una vez en el grupo de dos, sin exponer su identidad.

### Requirement: Conciliación de un lote
La API SHALL permitir al operador comparar filas originales por año y grado, rechazos, eventos vigentes distintos vinculados al lote y referencia agregada del ODS.
#### Scenario: Cobertura de la referencia
- **WHEN** un grupo solo existe en el ODS o carece de referencia
- **THEN** el informe conserva el grupo y distingue falta de referencia de un cero documentado.
#### Scenario: Acceso interno
- **WHEN** falta el token de operador
- **THEN** la consulta devuelve 401.

### Requirement: Cruces estadísticos
La API SHALL ofrecer matrices año por grado, campus por sexo y carrera por campus.
#### Scenario: Composición por fila
- **WHEN** se solicita un cruce admitido
- **THEN** cada celda observada devuelve conteos, denominador de titulaciones de su fila filtrada y porcentaje.
#### Scenario: Cruce inválido
- **WHEN** el cruce no está admitido
- **THEN** responde 400.

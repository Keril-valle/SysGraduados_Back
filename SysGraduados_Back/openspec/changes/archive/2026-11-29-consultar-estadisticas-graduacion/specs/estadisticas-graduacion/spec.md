## Purpose

Consultar estadísticas agregadas del sistema de graduados con filtros reproducibles y conteos verificables.

## ADDED Requirements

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

# TransMilenio

Muestra la hora estimada de llegada del próximo bus y los minutos que faltan para el paradero seleccionado. La hora corresponde a Bogotá.

## Configuración

1. Selecciona una barra, abre **Widgets** y pulsa **Agregar ruta** en **TransMilenio**.
2. Elige la **Ruta** y luego un **Paradero** disponible para esa ruta. Puedes agregar varias rutas o paraderos en la barra.
3. En el engranaje de la **Biblioteca de widgets**, ajusta el **Formato de hora** y **Actualizar cada**. La configuración inicial usa el formato de 24 horas y actualiza cada 30 segundos.

## Fuentes y disponibilidad

El widget consulta TransMilenio GTFS Realtime y el horario oficial GTFS. Cuando obtiene una predicción la identifica como **En tiempo real**. Cuando solo tiene una llegada según el horario, la identifica como **Programado**. Si no encuentra una llegada en los datos consultados, muestra **Sin datos**. El detalle indica el paradero y la procedencia de la lectura.

**Identificador** `transmilenio` · [Código fuente](../../TransMilenio.cs)

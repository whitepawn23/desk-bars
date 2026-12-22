# Cotización bursátil

Muestra la última cotización disponible del símbolo bursátil seleccionado. El detalle incluye la variación del día, el rango y la fecha de negociación. La ficha presenta los precios en USD.

En la **Biblioteca de widgets**, abre el engranaje de **Cotización bursátil**. Selecciona el **Símbolo bursátil**, decide si quieres **Mostrar la variación diaria en la barra** y ajusta **Actualizar cada**. La configuración inicial consulta IBM cada hora.

El widget usa Alpha Vantage. Para consultar otros símbolos, configura la variable de entorno de usuario `ALPHAVANTAGE_API_KEY` y reinicia Desk Bars. La implementación permite consultar IBM con el acceso público de demostración cuando no hay clave. La disponibilidad de las cotizaciones depende del acceso del proveedor. Si una actualización falla, puede conservar la última cotización para el mismo símbolo.

**Identificador** `stock-quote` · [Código fuente](../../StockQuote.cs)

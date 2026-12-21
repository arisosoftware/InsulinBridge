window.InsulinTabulator = {
  instances: {},
  mount(elementId, rows, dotNetRef) {
    const el = document.getElementById(elementId);
    if (!el || typeof Tabulator === 'undefined') return;

    if (this.instances[elementId]) {
      this.instances[elementId].replaceData(rows || []);
      return;
    }

    this.instances[elementId] = new Tabulator(el, {
      data: rows || [],
      layout: 'fitColumns',
      height: '380px',
      pagination: 'local',
      paginationSize: 20,
      columns: [
        {
          title: 'Time',
          field: 'timestamp',
          width: 170,
          formatter: c => new Date(c.getValue()).toLocaleString()
        },
        {
          title: 'Type',
          field: 'recordType',
          width: 135,
          formatter: c => {
            const v = c.getValue() || 'insulin inject';
            const bg = v === 'checkpoint' ? '#dbeafe' : '#dcfce7';
            const fg = v === 'checkpoint' ? '#1d4ed8' : '#15803d';
            return `<span style="background:${bg};color:${fg};padding:2px 6px;border-radius:4px;font-size:12px;">${v}</span>`;
          }
        },
        { title: 'Glucose', field: 'glucoseMmol', width: 95, hozAlign: 'right' },
        { title: 'Units', field: 'units', width: 85, hozAlign: 'right' },
        { title: 'Carbs', field: 'carbsGrams', width: 85, hozAlign: 'right' },
        { title: 'Purpose', field: 'purpose', minWidth: 150 },
        {
          title: 'Action',
          width: 95,
          hozAlign: 'center',
          formatter: () => '<button type="button" class="ib-del">Delete</button>',
          cellClick: (e, cell) => {
            if (!e.target.classList.contains('ib-del')) return;
            const id = cell.getRow().getData().id;
            dotNetRef.invokeMethodAsync('DeleteRecordFromJs', id);
          }
        }
      ]
    });
  },
  destroy(elementId) {
    if (this.instances[elementId]) {
      this.instances[elementId].destroy();
      delete this.instances[elementId];
    }
  }
};
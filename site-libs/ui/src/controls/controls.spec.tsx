import { addIcon, arrowUpIcon, checkIcon } from '@mysync/site-icons';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { useState } from 'react';
import { vi } from 'vitest';
import { Banner, Button, Checkbox, Dialog, FilterChips, ProgressBar, StatusBadge, Tabs, TextArea, TextField } from './index';

describe('Button', () => {
  it.each(['primary', 'secondary', 'quiet', 'destructive'] as const)('draws the %s variant, with a leading icon', (variant) => {
    const { container } = render(
      <Button variant={variant} icon={addIcon}>
        Add
      </Button>,
    );
    const button = screen.getByRole('button', { name: 'Add' });
    expect(button.className).toBe(`button ${variant}`);
    expect(button.getAttribute('type')).toBe('button');
    expect(container.querySelector('svg')?.getAttribute('data-icon')).toBe('add');
  });

  it('is secondary by default', () => {
    render(<Button>Rescan</Button>);
    expect(screen.getByRole('button').className).toBe('button secondary');
  });

  it('does nothing while disabled', async () => {
    const onClick = vi.fn();
    render(
      <Button disabled onClick={onClick}>
        Sync
      </Button>,
    );
    await userEvent.click(screen.getByRole('button'));
    expect(onClick).not.toHaveBeenCalled();
  });

  it('is disabled and busy while working, a spinner in place of its icon', async () => {
    const onClick = vi.fn();
    const { container } = render(
      <Button busy icon={addIcon} onClick={onClick}>
        Adding
      </Button>,
    );
    const button = screen.getByRole('button', { name: 'Adding' });
    expect(button.getAttribute('aria-busy')).toBe('true');
    expect((button as HTMLButtonElement).disabled).toBe(true);
    expect(container.querySelector('svg')).toBeNull();
    expect(container.querySelector('.spinner')).toBeTruthy();
    await userEvent.click(button);
    expect(onClick).not.toHaveBeenCalled();
  });
});

describe('StatusBadge', () => {
  it.each(['here', 'share', 'conflict', 'quiet'] as const)('shows a word and an icon on the %s tint', (tone) => {
    const { container } = render(
      <StatusBadge tone={tone} icon={tone === 'quiet' ? checkIcon : arrowUpIcon}>
        changed here
      </StatusBadge>,
    );
    const badge = container.querySelector('.status-badge');
    expect(badge?.className).toBe(`status-badge ${tone}`);
    expect(badge?.textContent).toBe('changed here');
    expect(badge?.querySelector('svg')).toBeTruthy();
  });
});

describe('FilterChips', () => {
  function Chips() {
    const [value, setValue] = useState<'all' | 'here'>('all');
    return (
      <FilterChips
        label="Show"
        value={value}
        onChange={setValue}
        chips={[
          { value: 'all', label: 'All', count: 1200 },
          { value: 'here', label: 'Here', count: 3 },
        ]}
      />
    );
  }

  it('presses one chip at a time, each with its count', async () => {
    render(<Chips />);
    const group = screen.getByRole('group', { name: 'Show' });
    expect(group).toBeTruthy();
    expect(screen.getByRole('button', { name: /All/ }).getAttribute('aria-pressed')).toBe('true');
    expect(screen.getByRole('button', { name: /All/ }).textContent).toContain((1200).toLocaleString());

    await userEvent.click(screen.getByRole('button', { name: /Here/ }));
    expect(screen.getByRole('button', { name: /Here/ }).getAttribute('aria-pressed')).toBe('true');
    expect(screen.getByRole('button', { name: /All/ }).getAttribute('aria-pressed')).toBe('false');
  });
});

describe('ProgressBar', () => {
  it('is a progressbar with its value, and the detail as its text', () => {
    const { container } = render(<ProgressBar label="Uploading" value={25} max={200} detail="1 of 8 files" />);
    const bar = screen.getByRole('progressbar', { name: 'Uploading' });
    expect(bar.getAttribute('aria-valuenow')).toBe('25');
    expect(bar.getAttribute('aria-valuemax')).toBe('200');
    expect(bar.getAttribute('aria-valuetext')).toBe('1 of 8 files');
    expect((container.querySelector('.progress-fill') as HTMLElement).style.transform).toBe('scaleX(0.125)');
  });

  it('keeps its fill between empty and full', () => {
    const { container } = render(<ProgressBar label="Downloading" value={500} max={100} />);
    expect((container.querySelector('.progress-fill') as HTMLElement).style.transform).toBe('scaleX(1)');
    expect(screen.getByRole('progressbar').getAttribute('aria-valuenow')).toBe('100');
  });

  it('has no value while the total is unknown', () => {
    const { container } = render(<ProgressBar label="Scanning" />);
    expect(screen.getByRole('progressbar').getAttribute('aria-valuenow')).toBeNull();
    expect(container.querySelector('.progress.indeterminate')).toBeTruthy();
  });
});

describe('Banner', () => {
  it.each([
    ['info', 'status', 'info'],
    ['warning', 'alert', 'alert'],
    ['error', 'alert', 'alert'],
  ] as const)('a %s banner is a %s with the %s icon', (tone, role, icon) => {
    const { container } = render(<Banner tone={tone}>Something happened</Banner>);
    expect(screen.getByRole(role).className).toBe(`banner ${tone}`);
    expect(container.querySelector('svg')?.getAttribute('data-icon')).toBe(icon);
  });

  it('can be dismissed', async () => {
    const onDismiss = vi.fn();
    render(
      <Banner tone="info" onDismiss={onDismiss}>
        Done
      </Banner>,
    );
    await userEvent.click(screen.getByRole('button', { name: 'Dismiss' }));
    expect(onDismiss).toHaveBeenCalledOnce();
  });
});

describe('Dialog', () => {
  function Host({ onConfirm = vi.fn() }: { onConfirm?: () => void }) {
    const [open, setOpen] = useState(false);
    return (
      <>
        <button type="button" onClick={() => setOpen(true)}>
          Open
        </button>
        {open ? (
          <Dialog
            title="Delete the note?"
            onClose={() => setOpen(false)}
            actions={
              <>
                <Button onClick={() => setOpen(false)}>Cancel</Button>
                <Button variant="destructive" onClick={onConfirm}>
                  Delete
                </Button>
              </>
            }
          >
            <p>It goes for everyone.</p>
          </Dialog>
        ) : null}
      </>
    );
  }

  it('is a labelled modal that takes focus, keeps Tab inside, closes on Esc and gives focus back', async () => {
    render(<Host />);
    const opener = screen.getByRole('button', { name: 'Open' });
    await userEvent.click(opener);

    const dialog = screen.getByRole('dialog', { name: 'Delete the note?' });
    expect(dialog.getAttribute('aria-modal')).toBe('true');
    expect(document.activeElement).toBe(screen.getByRole('button', { name: 'Cancel' }));

    await userEvent.tab();
    expect(document.activeElement).toBe(screen.getByRole('button', { name: 'Delete' }));
    await userEvent.tab();
    expect(document.activeElement).toBe(screen.getByRole('button', { name: 'Cancel' }));
    await userEvent.tab({ shift: true });
    expect(document.activeElement).toBe(screen.getByRole('button', { name: 'Delete' }));

    await userEvent.keyboard('{Escape}');
    expect(screen.queryByRole('dialog')).toBeNull();
    expect(document.activeElement).toBe(opener);
  });

  it('puts the safe action first and the main action last', async () => {
    render(<Host />);
    await userEvent.click(screen.getByRole('button', { name: 'Open' }));
    const buttons = [...screen.getByRole('dialog').querySelectorAll('.dialog-actions button')].map((button) => button.textContent);
    expect(buttons).toEqual(['Cancel', 'Delete']);
  });

  it('focuses its first field when it has one', () => {
    render(
      <Dialog title="Push" onClose={vi.fn()} actions={<Button>Cancel</Button>}>
        <TextField label="Item" value="docs" readOnly />
        <TextField label="Share name" value="" onChange={vi.fn()} />
      </Dialog>,
    );
    expect(document.activeElement).toBe(screen.getByLabelText('Share name'));
  });
});

describe('TextField and TextArea', () => {
  function Field({ area = false }: { area?: boolean }) {
    const [value, setValue] = useState('');
    const error = value === 'bad' ? 'Not a share name.' : undefined;
    return area ? (
      <TextArea label="Note" value={value} onChange={setValue} maxLength={10} hint="Everyone with the share sees it." />
    ) : (
      <TextField label="Share name" value={value} onChange={setValue} error={error} maxLength={40} />
    );
  }

  it('labels the field, counts characters and shows an error under it', async () => {
    render(<Field />);
    const input = screen.getByLabelText('Share name');
    expect(screen.getByText('0 / 40')).toBeTruthy();
    await userEvent.type(input, 'bad');
    expect(screen.getByText('3 / 40')).toBeTruthy();
    expect(screen.getByText('Not a share name.')).toBeTruthy();
    expect(input.getAttribute('aria-invalid')).toBe('true');
    expect(input.getAttribute('aria-describedby')).toBeTruthy();
  });

  it('stops a text box at its maximum and shows the hint', async () => {
    render(<Field area />);
    const area = screen.getByLabelText('Note');
    await userEvent.type(area, 'one two three four');
    expect((area as HTMLTextAreaElement).value).toBe('one two th');
    expect(screen.getByText('10 / 10')).toBeTruthy();
    expect(screen.getByText('Everyone with the share sees it.')).toBeTruthy();
  });

  it('calls onEnter on Enter', async () => {
    const onEnter = vi.fn();
    render(<TextField label="Title" value="" onChange={vi.fn()} onEnter={onEnter} />);
    await userEvent.type(screen.getByLabelText('Title'), '{Enter}');
    expect(onEnter).toHaveBeenCalledOnce();
  });

  it('has a checkbox', async () => {
    const onChange = vi.fn();
    render(<Checkbox label="Create it if it doesn't exist" checked={false} onChange={onChange} />);
    await userEvent.click(screen.getByLabelText("Create it if it doesn't exist"));
    expect(onChange).toHaveBeenCalledWith(true);
  });
});

describe('Tabs', () => {
  function Host() {
    const [value, setValue] = useState<'files' | 'conflicts' | 'notes'>('files');
    return (
      <Tabs
        label="Views"
        value={value}
        onChange={setValue}
        tabs={[
          { value: 'files', label: 'Files' },
          { value: 'conflicts', label: 'Conflicts', count: 2 },
          { value: 'notes', label: 'Notes' },
        ]}
      />
    );
  }

  it('selects one tab; arrows, Home and End move the selection and focus', async () => {
    render(<Host />);
    const files = screen.getByRole('tab', { name: 'Files' });
    expect(screen.getByRole('tablist', { name: 'Views' })).toBeTruthy();
    expect(files.getAttribute('aria-selected')).toBe('true');
    expect(files.tabIndex).toBe(0);
    expect(screen.getByRole('tab', { name: /Conflicts/ }).tabIndex).toBe(-1);

    files.focus();
    await userEvent.keyboard('{ArrowRight}');
    expect(screen.getByRole('tab', { name: /Conflicts/ }).getAttribute('aria-selected')).toBe('true');
    expect(document.activeElement).toBe(screen.getByRole('tab', { name: /Conflicts/ }));
    await userEvent.keyboard('{End}');
    expect(screen.getByRole('tab', { name: 'Notes' }).getAttribute('aria-selected')).toBe('true');
    await userEvent.keyboard('{ArrowRight}');
    expect(files.getAttribute('aria-selected')).toBe('true');
    await userEvent.keyboard('{ArrowLeft}');
    expect(screen.getByRole('tab', { name: 'Notes' }).getAttribute('aria-selected')).toBe('true');
    await userEvent.keyboard('{Home}');
    expect(files.getAttribute('aria-selected')).toBe('true');
  });
});

import { render, screen } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import { WelcomeDropZone } from './components/WelcomeDropZone';

describe('WelcomeDropZone', () => {
  it('renders clean drop zone and primary file actions', () => {
    render(
      <WelcomeDropZone
        isDragging={false}
        onPickFiles={vi.fn()}
        onPickFolder={vi.fn()}
        onPasteClipboard={vi.fn()}
      />,
    );

    expect(screen.getByText(/Drop images or folders to resize/i)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /Browse Images/i })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /Browse Folder/i })).toBeInTheDocument();
    expect(screen.getByText(/original format/i)).toBeInTheDocument();
  });
});

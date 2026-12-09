import { describe, it, expect, vi, beforeEach } from 'vitest';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { BrowserRouter } from 'react-router-dom';
import { RegisterForm } from '../components/RegisterForm';
import * as useRegisterHook from '../hooks/useRegister';

// Mock useRegister hook
vi.mock('../hooks/useRegister', () => ({
  useRegister: vi.fn(),
}));

const createWrapper = () => {
  return ({ children }: { children: React.ReactNode }) => <BrowserRouter>{children}</BrowserRouter>;
};

describe('RegisterForm - mensagens de validação', () => {
  const mockMutate = vi.fn();

  beforeEach(() => {
    vi.clearAllMocks();
    vi.mocked(useRegisterHook.useRegister).mockReturnValue({
      mutate: mockMutate,
      isPending: false,
      error: null,
    } as any);
  });

  it('deve exibir as mensagens de campos obrigatórios vazios', async () => {
    const user = userEvent.setup();
    render(<RegisterForm />, { wrapper: createWrapper() });

    await user.click(screen.getByRole('button', { name: 'Criar conta' }));

    expect(
      await screen.findByText('Nome deve ter no mínimo 3 caracteres', { selector: 'p' })
    ).toBeInTheDocument();
    expect(await screen.findByText('Email inválido', { selector: 'p' })).toBeInTheDocument();
    expect(
      await screen.findByText('Senha deve ter no mínimo 6 caracteres', { selector: 'p' })
    ).toBeInTheDocument();
    expect(mockMutate).not.toHaveBeenCalled();
  });

  it('deve exibir "Email inválido" para e-mail sem domínio completo', async () => {
    // O type="email" do input bloqueia valores como "invalid-email" antes do Zod,
    // então o caso usa um e-mail que passa na checagem do navegador e falha no Zod.
    const user = userEvent.setup();
    render(<RegisterForm />, { wrapper: createWrapper() });

    await user.type(screen.getByLabelText('Nome'), 'Usuário Teste');
    await user.type(screen.getByLabelText('Email'), 'usuario@dominio');
    await user.type(screen.getByLabelText('Senha'), '123456');
    await user.type(screen.getByLabelText('Confirmar Senha'), '123456');
    await user.click(screen.getByRole('button', { name: 'Criar conta' }));

    expect(await screen.findByText('Email inválido', { selector: 'p' })).toBeInTheDocument();
    expect(mockMutate).not.toHaveBeenCalled();
  });

  it('deve exibir "As senhas não coincidem" quando a confirmação é diferente', async () => {
    const user = userEvent.setup();
    render(<RegisterForm />, { wrapper: createWrapper() });

    await user.type(screen.getByLabelText('Nome'), 'Usuário Teste');
    await user.type(screen.getByLabelText('Email'), 'usuario@teste.com');
    await user.type(screen.getByLabelText('Senha'), '123456');
    await user.type(screen.getByLabelText('Confirmar Senha'), '654321');
    await user.click(screen.getByRole('button', { name: 'Criar conta' }));

    expect(
      await screen.findByText('As senhas não coincidem', { selector: 'p' })
    ).toBeInTheDocument();
    expect(mockMutate).not.toHaveBeenCalled();
  });
});

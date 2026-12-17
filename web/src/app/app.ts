import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { RouterOutlet } from '@angular/router';
import { ThemeService } from './core/services/theme.service';

/** Root: only the router outlet. The visible frame (header, footer, nav) is the Shell layout under /:lang. */
@Component({
  selector: 're-root',
  imports: [RouterOutlet],
  templateUrl: './app.html',
  styleUrl: './app.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class App {
  // Instantiated early so the theme class is on <html> before the first render (SSR and browser).
  private readonly theme = inject(ThemeService);
}

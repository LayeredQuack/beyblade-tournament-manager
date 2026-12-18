import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';

export interface ProfilePictureUploadResult {
  url: string;
  fileName: string;
  sizeBytes: number;
}

const MAX_BYTES = 2 * 1024 * 1024;
const ALLOWED_TYPES = new Set(['image/jpeg', 'image/png', 'image/webp', 'image/gif']);

@Injectable({
  providedIn: 'root'
})
export class ProfilePictureService {
  private readonly http = inject(HttpClient);

  validateFile(file: File | null | undefined): string | null {
    if (!file) {
      return 'Choose an image file.';
    }
    if (file.size > MAX_BYTES) {
      return 'Profile pictures must be 2 MB or smaller.';
    }
    if (file.type && !ALLOWED_TYPES.has(file.type)) {
      return 'Use a JPEG, PNG, WebP, or GIF image.';
    }
    return null;
  }

  async upload(file: File): Promise<string> {
    const localError = this.validateFile(file);
    if (localError) {
      throw new Error(localError);
    }

    const body = new FormData();
    body.append('file', file, file.name);

    try {
      const result = await firstValueFrom(
        this.http.post<ProfilePictureUploadResult>('/api/uploads/profile-picture', body)
      );
      if (!result?.url) {
        throw new Error('The server did not return a picture URL.');
      }
      return result.url;
    } catch (err) {
      throw new Error(readHttpError(err));
    }
  }
}

function readHttpError(err: unknown): string {
  if (err instanceof HttpErrorResponse) {
    const body = err.error as { message?: string } | string | null;
    if (body && typeof body === 'object' && body.message) {
      return body.message;
    }
    if (typeof body === 'string' && body.trim()) {
      return body;
    }
    if (err.status === 0) {
      return 'Could not reach the server to upload the picture.';
    }
    return err.statusText || 'Picture upload failed.';
  }
  if (err instanceof Error && err.message) {
    return err.message;
  }
  return 'Picture upload failed.';
}
